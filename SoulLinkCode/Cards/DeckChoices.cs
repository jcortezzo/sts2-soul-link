using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.addons.mega_text;
using SoulLink.Core;
using SoulLink.Core.Cards;
using SoulLink.Core.Decisions;
using SoulLink.Core.Sync;
using SoulLink.SoulLinkCode.Linking;
using SoulLink.SoulLinkCode.Ui;

namespace SoulLink.SoulLinkCode.Cards;

/// <summary>
/// Links card choices that follow a linked choice: the card to Smith, remove, transform, enchant or otherwise pick
/// after everyone took the same event option, campfire option or shop slot. Deck cards are matched by the card
/// matching setting; cards offered on the spot, like Room Full of Cheese's commons, are matched by slot.
/// </summary>
/// <remarks>
/// <para>
/// The player picks on the game's own screen as usual. When the screen would finish with their pick, the pick goes to
/// the host as a vote or a first-click choice instead and the screen stays open, so with everyone agrees they can
/// change it. Once the host commits the local player's cards, the screen finishes with those.
/// </para>
/// <para>
/// On "choose N" screens, like Yummy Cookie's four upgrades, each click also shares the selection so far, which
/// teammates see as faded portraits until it's confirmed. Confirming or cancelling the game's preview keeps the
/// selection; unselecting a card takes a confirmed pick back, so the player has to confirm again.
/// </para>
/// </remarks>
internal static class DeckChoices
{
    /// <summary>How long after a linked choice a card screen opening still counts as following from it.</summary>
    private const ulong ContextWindowMsec = 15000;

    /// <summary>How long a pick waits for teammates' screens to open before it's sent anyway.</summary>
    private const ulong HoldLimitMsec = 8000;

    private static readonly AccessTools.FieldRef<NCardGridSelectionScreen, IReadOnlyList<CardModel>?> CardsField =
        AccessTools.FieldRefAccess<NCardGridSelectionScreen, IReadOnlyList<CardModel>?>("_cards");

    private static readonly AccessTools.FieldRef<NCardGridSelectionScreen, TaskCompletionSource<IEnumerable<CardModel>>?> CompletionField =
        AccessTools.FieldRefAccess<NCardGridSelectionScreen, TaskCompletionSource<IEnumerable<CardModel>>?>("_completionSource");

    private static readonly AccessTools.FieldRef<NCardGridSelectionScreen, NCardGrid?> GridField =
        AccessTools.FieldRefAccess<NCardGridSelectionScreen, NCardGrid?>("_grid");

    private static readonly Dictionary<string, int> ScreensPerContext = new(StringComparer.Ordinal);

    /// <summary>Each screen type's field holding the cards the player has selected so far.</summary>
    private static readonly Dictionary<Type, FieldInfo?> SelectedFields = new();

    /// <summary>Each screen type's field holding its prompt, the line of text under the cards.</summary>
    private static readonly Dictionary<Type, FieldInfo?> PromptFields = new();

    /// <summary>The prompt's own text while it says what a pick is waiting for.</summary>
    private const string PromptMeta = "soul_link_prompt";

    /// <summary>
    /// Linked picks the local player backed out of, by the action they came from. Backing out takes the pick back but
    /// keeps the player in it, so teammates' picks still wait for theirs, and opening a screen for the same action again
    /// rejoins it. The player only leaves it by doing something else instead or leaving the room.
    /// </summary>
    private static readonly Dictionary<string, OpenScreen> BackedOut = new(StringComparer.Ordinal);

    private static ChoiceContext? _context;
    private static OpenScreen? _open;
    private static bool _scheduled;
    private static bool _checkingHeld;

    /// <summary>The screen whose overlay mustn't close while its pick is intercepted.</summary>
    public static NCardGridSelectionScreen? KeepOpen { get; set; }

    /// <summary>Forgets everything from the last run.</summary>
    public static void Reset()
    {
        ScreensPerContext.Clear();
        BackedOut.Clear();
        _context = null;
        _open = null;
        KeepOpen = null;
    }

    /// <summary>
    /// Marks the linked choice the local player just made, so a card screen it opens is linked with the screens of
    /// the players who made the same choice.
    /// </summary>
    /// <param name="table">The linked decision's table.</param>
    /// <param name="option">The option taken.</param>
    /// <param name="sameChoice">The players who made the same choice, who will get the same screen.</param>
    /// <param name="binding">
    /// Whether the screen can't be backed out of, like a shop purchase's: it was decided for everyone, so its close
    /// button is taken away.
    /// </param>
    public static void Acting(string table, string option, Func<IReadOnlyList<PlayerId>> sameChoice, bool binding = false)
    {
        var action = ActionKey.Of(table, option);
        LeaveBackedOut(except: action);
        _context = new ChoiceContext($"{table}|{option}", action, sameChoice, Time.GetTicksMsec(), binding);
    }

    /// <summary>The local player is leaving the room: picks they backed out of there no longer wait for them.</summary>
    public static void LeavingRoom() => LeaveBackedOut(except: null);

    /// <summary>Whether the mod links this screen's pick.</summary>
    public static bool IsLinked(NCardGridSelectionScreen screen) =>
        _open is { } open && ReferenceEquals(open.Screen, screen) && GodotObject.IsInstanceValid(screen) && OptionLinks.Session is not null;

    /// <summary>
    /// Called when the game starts waiting for a card screen: links it if it follows a linked choice. Combat's card
    /// screens are never linked.
    /// </summary>
    public static void Opened(NCardGridSelectionScreen screen)
    {
        _open = null;
        if (screen is NCombatPileCardSelectScreen
            || OptionLinks.Session is not { } session
            || _context is not { } context
            || Time.GetTicksMsec() - context.Since > ContextWindowMsec
            || CardsField(screen) is not { Count: > 0 } cards)
        {
            return;
        }

        var ids = cards.Select(CardIds.IdOf).ToList();
        var fromDeck = ids.TrueForAll(id => id is not null);
        if (!fromDeck && ids.Exists(id => id is not null))
        {
            return;
        }

        var pickCount = Math.Max(1, PrefsOf(screen)?.MaxSelect ?? 1);
        OpenScreen? reopening = null;
        if (BackedOut.Remove(context.Action, out var earlier))
        {
            if (earlier.FromDeck == fromDeck && earlier.PickCount == pickCount)
            {
                reopening = earlier;
            }
            else
            {
                Leave(earlier);
            }
        }

        var table = reopening?.Table ?? $"{context.Key}/cards-{ScreensPerContext[context.Key] = ScreensPerContext.GetValueOrDefault(context.Key) + 1}";
        var join = new GatedOp(
            table,
            fromDeck ? SyncActions.CardsJoin : SyncActions.OptionsJoin,
            fromDeck
                ? CardTable.JoinArgs(pickCount, ids.Select(id => new ScreenCard(id!.Value)))
                : OptionTable.JoinArgs(pickCount, Enumerable.Range(1, cards.Count).Select(slot => new DecisionOption(OptionKey.Slot(slot)))));
        _open = new OpenScreen(screen, table, fromDeck, pickCount, cards, context.SameChoice, join, context.Action);
        MainFile.Logger.Info($"Soul Link {(reopening is null ? "linked" : "reopened")} the card screen {table}: {cards.Count} {(fromDeck ? "deck" : "offered")} card(s), pick {pickCount}.");
        if (context.Binding)
        {
            MakeUncancelable(screen);
        }

        session.Submit(table, join.Action, join.Args, accepted =>
            MainFile.Logger.Info($"Soul Link's card screen {table} {(accepted ? "joined" : "was refused by")} the host."));
        if (!fromDeck)
        {
            // Cards offered on the spot are rolled on each player's own machine, so they're shared for slot peek.
            var slots = cards.Select((card, i) => new KeyValuePair<string, string>(OptionKey.Slot(i + 1).Value, PeekTips.CardValue(card)));
            session.Submit(table, SyncActions.PeekSet, SyncState.PeekArgs(slots));
        }

        Schedule();
    }

    /// <summary>
    /// The player's pick, taken from the screen as it was about to finish: sent to the host, unless it can't be linked,
    /// in which case the screen finishes with it as usual.
    /// </summary>
    public static void Picked(NCardGridSelectionScreen screen, IReadOnlyList<CardModel> picked)
    {
        if (_open is not { } open || !ReferenceEquals(open.Screen, screen))
        {
            Finish(screen, picked);
            return;
        }

        if (picked.Count != open.PickCount || picked.Any(card => IndexOf(open.Cards, card) < 0))
        {
            MainFile.Logger.Info($"Soul Link left a pick of {picked.Count} on {open.Table} unlinked.");
            _open = null;
            Leave(open);
            Finish(screen, picked);
            return;
        }

        // The selection that's confirmed is shared first, so teammates see it before the pick arrives.
        if (open.SharesSelection && !SameCards(open.Marked, picked))
        {
            open = Mark(open, picked);
        }

        // Confirming the pick that's already the player's vote, or on its way, keeps it rather than taking it back. A pick
        // whose answer never came is sent again once the click gate stops waiting for that answer.
        if (SameCards(open.Sent, picked) || (SameCards(open.Sending, picked) && ClickGate.IsBusy) || SameCards(open.Held?.Cards, picked))
        {
            if (open.SharesSelection)
            {
                Callable.From(() => BackToCards(screen)).CallDeferred();
            }

            return;
        }

        // The wait for teammates' screens counts from the first confirm, so confirming again doesn't restart it.
        var since = open.HoldStarted ?? Time.GetTicksMsec();
        _open = open with { Held = new HeldPick(picked, since), HoldStarted = since };
        Pump();
        Views.Refresh("card choice", Refresh);
        Callable.From(() => BackToCards(screen)).CallDeferred();
    }

    /// <summary>
    /// Takes the player from their pick's preview back to the cards, as the preview's back button does, while the
    /// pick waits for teammates: their portrait shows on the card they picked and teammates' portraits on theirs, and
    /// they can still pick another. On "choose N" screens the selection stays, so they can unselect a card to change
    /// it. Screens without a preview stay as they are.
    /// </summary>
    private static void BackToCards(NCardGridSelectionScreen screen)
    {
        if (_open is not { } open || !ReferenceEquals(open.Screen, screen) || !GodotObject.IsInstanceValid(screen)
            || AccessTools.Method(screen.GetType(), "CancelSelection", [typeof(NButton)]) is not { } back)
        {
            return;
        }

        back.Invoke(screen, [null]);
        Refresh();
    }

    /// <summary>Checks for picks to send or finish after the linked state changed. Once per frame at most.</summary>
    public static void Schedule()
    {
        if (_scheduled)
        {
            return;
        }

        _scheduled = true;
        Callable.From(Run).CallDeferred();
    }

    /// <summary>
    /// Whether a click on a linked "choose N" screen should be ignored: once the selection is full, a card that isn't
    /// selected can't be added, and the player unselects one first. The game itself only allows that while its
    /// preview is open, which the mod closes so the player can see teammates' selections.
    /// </summary>
    public static bool BlocksClick(NCardGridSelectionScreen screen, CardModel card) =>
        SharedScreen(screen) is { } open
        && SelectedOn(screen) is { } selected
        && selected.Count >= open.PickCount
        && !selected.Contains(card);

    /// <summary>
    /// After a click on a linked "choose N" screen: shares the selection so far with the host, so teammates see it
    /// before anyone confirms. A selection that no longer matches the player's confirmed pick takes that pick back.
    /// </summary>
    public static void SelectionChanged(NCardGridSelectionScreen screen)
    {
        if (SharedScreen(screen) is not { } open || SelectedOn(screen) is not { } selected)
        {
            return;
        }

        var current = open.Cards.Where(selected.Contains).ToList();
        if (!SameCards(open.Marked ?? [], current))
        {
            Mark(open, current);
        }
    }

    /// <summary>The selection to put back after the game's cancel clears it, on a linked "choose N" screen.</summary>
    public static IReadOnlyList<CardModel>? KeptOnCancel(NCardGridSelectionScreen screen) =>
        SharedScreen(screen) is not null && SelectedOn(screen) is { Count: > 0 } selected ? selected.ToList() : null;

    /// <summary>Puts a selection back on the screen after the game's cancel cleared it.</summary>
    public static void Restore(NCardGridSelectionScreen screen, IReadOnlyList<CardModel> kept)
    {
        if (SelectedOn(screen) is not { } selected || GridField(screen) is not { } grid || !GodotObject.IsInstanceValid(grid))
        {
            return;
        }

        foreach (var card in kept)
        {
            if (selected.Add(card))
            {
                grid.HighlightCard(card);
            }
        }

        SelectionChanged(screen);
        Refresh();
    }

    /// <summary>
    /// After the game closed the linked screen without the mod finishing it, as when the player backs out of a screen
    /// that allows it, like Smith's. Backing out isn't a pick: it takes back anything the player picked or selected, but
    /// they stay in the linked pick, so teammates' picks keep waiting for theirs. Opening the same action again rejoins
    /// it; doing something else instead or leaving the room leaves it.
    /// </summary>
    public static void Closed(NCardGridSelectionScreen screen)
    {
        if (_open is not { } open || !ReferenceEquals(open.Screen, screen))
        {
            return;
        }

        _open = null;
        SetStatus(screen, null);
        if (OptionLinks.Session is not { } session)
        {
            return;
        }

        BackedOut[open.Action] = open with { Held = null, HoldStarted = null, Sending = null, Sent = null, Marked = null };
        if (Decision(open)?.CommittedCards is not null)
        {
            // Decided just as the player backed out: opening the screen again finishes it with the decided cards.
            MainFile.Logger.Info($"Soul Link backed out of the card screen {open.Table} after its pick was decided; opening it again takes that pick.");
            return;
        }

        session.Submit(open.Table, open.FromDeck ? SyncActions.CardsMark : SyncActions.OptionsMark, [], accepted =>
            MainFile.Logger.Info(accepted
                ? $"Soul Link backed out of the card screen {open.Table}: its pick is taken back, and teammates' picks wait until it's opened again."
                : $"Soul Link backed out of the card screen {open.Table}, but its pick couldn't be taken back."));
    }

    /// <summary>Leaves the picks the local player backed out of, other than the one for this action.</summary>
    private static void LeaveBackedOut(string? except)
    {
        foreach (var (key, open) in BackedOut.Where(entry => entry.Key != except).ToList())
        {
            BackedOut.Remove(key);
            Leave(open);
        }
    }

    /// <summary>
    /// Shows who picked which card, dims cards the local player can't pick, and says in the prompt what a confirmed
    /// pick is waiting for.
    /// </summary>
    public static void Refresh()
    {
        if (_open is not { } open || !GodotObject.IsInstanceValid(open.Screen) || OptionLinks.Session is not { } session)
        {
            return;
        }

        var grid = GridField(open.Screen);
        var decision = Decision(open);
        var views = decision?.Views.ToList();

        // On "choose N" screens the local player's portrait follows their own screen: solid on a confirmed pick, faded
        // on cards they've only selected. The local copy of the linked state can lag behind their clicks.
        var selected = open.SharesSelection ? SelectedOn(open.Screen) : null;
        var confirmed = open.Held?.Cards ?? open.Sending ?? (open.SharesSelection ? open.Sent : null);
        foreach (var card in open.Cards)
        {
            if (grid?.GetCardHolder(card) is not { } holder || !GodotObject.IsInstanceValid(holder))
            {
                continue;
            }

            var view = views?.FirstOrDefault(entry => entry.Card == card);
            Dim.Set(holder, view?.State is OptionState.Locked or OptionState.GreyedOut or OptionState.NotChosen);
            var backers = new List<PlayerId>();
            var tentative = new List<PlayerId>();
            if (confirmed?.Contains(card) == true)
            {
                backers.Add(session.Me);
            }
            else if (selected?.Contains(card) == true)
            {
                backers.Add(session.Me);
                tentative.Add(session.Me);
            }

            if (view is { } shown)
            {
                backers.AddRange(shown.Backers.Where(player => !backers.Contains(player) && (!open.SharesSelection || player != session.Me)));
                foreach (var marker in shown.Markers.Where(player => !backers.Contains(player)))
                {
                    backers.Add(marker);
                    tentative.Add(marker);
                }
            }

            VoteIcons.Show(holder, VoteIcons.BoundsOf(holder, holder.Hitbox), backers, relativeHeight: VoteIcons.OnCards, tentative: tentative);
        }

        SetStatus(open.Screen, StatusOf(open, decision, session));
    }

    /// <summary>
    /// What the local player's confirmed pick is waiting for: teammates in the same action whose screens haven't opened,
    /// with the seconds it still waits for them, or teammates on the screen who haven't picked. Null if neither.
    /// </summary>
    private static string? StatusOf(OpenScreen open, LinkedPick? decision, SoulLinkSession session)
    {
        var me = session.Me;
        List<string> catchingUp = [];
        var secondsLeft = 0;
        if (open.Held is { } held)
        {
            var joined = decision?.Participants ?? [];
            catchingUp = open.SameChoice().Where(player => player != me && !joined.Contains(player)).Select(session.NameOf).ToList();
            var waited = Time.GetTicksMsec() - held.Since;
            secondsLeft = waited >= HoldLimitMsec ? 0 : (int)((HoldLimitMsec - waited + 999) / 1000);
        }

        var confirmed = open.Held is not null || open.Sending is not null || open.Sent is not null;
        List<string> notPicked = confirmed && decision is { CommittedCards: null }
            ? decision.NotPicked(me).Select(session.NameOf).ToList()
            : [];
        return PickWait.Text(catchingUp, secondsLeft, notPicked);
    }

    /// <summary>
    /// Puts a status in place of the screen's prompt, in the game's own text under the cards, or the prompt back for
    /// null. Screens without a prompt show only the portraits.
    /// </summary>
    private static void SetStatus(NCardGridSelectionScreen screen, string? status)
    {
        if (!GodotObject.IsInstanceValid(screen) || PromptOf(screen) is not { } prompt || !GodotObject.IsInstanceValid(prompt))
        {
            return;
        }

        if (status is null)
        {
            if (prompt.HasMeta(PromptMeta))
            {
                prompt.Text = prompt.GetMeta(PromptMeta).AsString();
                prompt.RemoveMeta(PromptMeta);
            }

            return;
        }

        if (!prompt.HasMeta(PromptMeta))
        {
            prompt.SetMeta(PromptMeta, prompt.Text);
        }

        if (prompt.Text != status)
        {
            prompt.Text = status;
        }
    }

    private static MegaRichTextLabel? PromptOf(NCardGridSelectionScreen screen)
    {
        var type = screen.GetType();
        if (!PromptFields.TryGetValue(type, out var field))
        {
            field = AccessTools.Field(type, "_infoLabel");
            PromptFields[type] = field;
        }

        return field?.GetValue(screen) as MegaRichTextLabel;
    }

    /// <summary>
    /// Slot peek on a linked card screen: the card each teammate would take for the hovered card, or their card in the
    /// same slot for cards offered on the spot. Null when the holder isn't on the linked screen.
    /// </summary>
    public static IReadOnlyList<IHoverTip>? Peek(NCardHolder holder)
    {
        if (_open is not { } open || !GodotObject.IsInstanceValid(open.Screen) || !open.Screen.IsAncestorOf(holder))
        {
            return null;
        }

        if (OptionLinks.Session is not { } session || holder.CardModel is not { } card)
        {
            return [];
        }

        var index = IndexOf(open.Cards, card);
        if (index < 0)
        {
            return [];
        }

        if (!open.FromDeck)
        {
            return PeekTips.SharedCards(session, open.Table, OptionKey.Slot(index + 1), card);
        }

        if (session.State.Find<CardTable>(open.Table)?.Decision is not { } decision
            || !decision.IsParticipant(session.Me)
            || CardIds.IdOf(card) is not { } id)
        {
            return [];
        }

        var tips = new List<IHoverTip>();
        foreach (var player in decision.Participants.Where(player => player != session.Me))
        {
            if (decision.MatchFor(session.Me, Selection.Of(id), player) is not { } match)
            {
                tips.Add(PeekTips.About(player, "Has no matching card."));
                continue;
            }

            foreach (var theirs in match.Items)
            {
                if (OptionLinks.PlayerOf(player) is { } teammate && CardIds.CardOf(teammate, theirs) is { } model)
                {
                    tips.AddRange(PeekTips.Card(player, model, card, "Would pick", "from their deck"));
                }
            }
        }

        return tips;
    }

    private static int IndexOf(IReadOnlyList<CardModel> cards, CardModel card)
    {
        for (var i = 0; i < cards.Count; i++)
        {
            if (ReferenceEquals(cards[i], card))
            {
                return i;
            }
        }

        return -1;
    }

    private static CardSelectorPrefs? PrefsOf(NCardGridSelectionScreen screen) =>
        AccessTools.Field(screen.GetType(), "_prefs")?.GetValue(screen) is CardSelectorPrefs prefs ? prefs : null;

    private static void Run()
    {
        _scheduled = false;
        try
        {
            Pump();
            Refresh();
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"Soul Link couldn't do a linked card pick: {ex}");
        }
    }

    private static void Pump()
    {
        if (_open is not { } open || OptionLinks.Session is not { } session)
        {
            return;
        }

        if (!GodotObject.IsInstanceValid(open.Screen))
        {
            _open = null;
            return;
        }

        var decision = Decision(open);
        if (decision?.CommittedCards is { } committed)
        {
            _open = null;
            MainFile.Logger.Info($"Soul Link picked {committed.Count} card(s) on {open.Table}.");
            Finish(open.Screen, committed);
            return;
        }

        if (open.Held is not { } held)
        {
            return;
        }

        var joined = decision?.Participants ?? [];
        var awaited = open.SameChoice().Where(player => player != session.Me && !joined.Contains(player)).ToList();
        if ((awaited.Count > 0 && Time.GetTicksMsec() - held.Since < HoldLimitMsec) || ClickGate.IsBusy)
        {
            // Waiting for teammates' screens, or for the host to answer an earlier click, which would drop this one.
            CheckHeldLater();
            return;
        }

        if (awaited.Count > 0)
        {
            MainFile.Logger.Warn($"Soul Link stopped waiting for {string.Join(", ", awaited.Select(session.NameOf))}'s card screen on {open.Table}; they follow the pick when it opens.");
        }

        _open = open with { Held = null, Sending = held.Cards };

        // The pick carries the screen's join until this peer has seen the host accept it, so a join that got lost on
        // the way can't leave the player out of the linked choice. The host ignores a join it already has.
        var joining = !session.HasJoined(open.Join.Table, open.Join.Action, open.Join.Args);
        MainFile.Logger.Info($"Soul Link sent a pick of {held.Cards.Count} card(s) on {open.Table}{(joining ? " with the screen's join" : "")}.");
        var op = open.FromDeck
            ? new GatedOp(open.Table, SyncActions.CardsChoose, held.Cards.Select(card => SyncArgs.Number(CardIds.IdOf(card)!.Value.Value)).ToList(), state =>
                state.Find<CardTable>(open.Table)?.Decision is { } cards && cards.IsParticipant(session.Me)
                    ? cards.CanCommit(session.Me, new Selection<CardId>(held.Cards.Select(card => CardIds.IdOf(card)!.Value)))
                    : null)
            : OptionLinks.Choose(open.Table, held.Cards.Select(card => OptionKey.Slot(IndexOf(open.Cards, card) + 1)).ToArray());
        ClickGate.Request(joining ? [open.Join, op] : [op], accepted => Answered(open.Screen, held.Cards, accepted));
    }

    /// <summary>The host's answer to a pick. A refused pick can be made again.</summary>
    private static void Answered(NCardGridSelectionScreen screen, IReadOnlyList<CardModel> pick, bool accepted)
    {
        // An answer for a pick that was sent again, or replaced by another, says nothing about the pick on its way now.
        if (_open is not { } open || !ReferenceEquals(open.Screen, screen) || !SameCards(open.Sending, pick))
        {
            return;
        }

        _open = accepted ? open with { Sending = null, Sent = pick } : open with { Sending = null, Sent = null };
        MainFile.Logger.Info($"Soul Link's pick on {open.Table} was {(accepted ? "taken" : "refused")} (in the linked choice: {Decision(open) is not null}).");
        if (!accepted)
        {
            Views.Refresh("card choice", Refresh);
        }
    }

    private static bool SameCards(IReadOnlyList<CardModel>? cards, IReadOnlyList<CardModel> picked) =>
        cards is not null && cards.Count == picked.Count && cards.All(card => picked.Contains(card));

    /// <summary>The local player's linked screen, if it's this one and shares its selection.</summary>
    private static OpenScreen? SharedScreen(NCardGridSelectionScreen screen) =>
        _open is { SharesSelection: true } open && ReferenceEquals(open.Screen, screen) && GodotObject.IsInstanceValid(screen) ? open : null;

    /// <summary>The cards the player has selected on the screen so far, or null for a screen that doesn't keep them.</summary>
    private static HashSet<CardModel>? SelectedOn(NCardGridSelectionScreen screen)
    {
        var type = screen.GetType();
        if (!SelectedFields.TryGetValue(type, out var field))
        {
            field = AccessTools.Field(type, "_selectedCards");
            SelectedFields[type] = field;
        }

        return field?.GetValue(screen) as HashSet<CardModel>;
    }

    /// <summary>
    /// Sends the player's selection so far to the host, with the screen's join until this peer has seen it accepted.
    /// The host takes back a confirmed pick that doesn't match it, so this peer stops counting on that pick too.
    /// </summary>
    private static OpenScreen Mark(OpenScreen open, IReadOnlyList<CardModel> selection)
    {
        var marked = open with
        {
            Marked = selection,
            Held = SameCards(open.Held?.Cards, selection) ? open.Held : null,
            Sending = SameCards(open.Sending, selection) ? open.Sending : null,
            Sent = SameCards(open.Sent, selection) ? open.Sent : null,
        };
        _open = marked;
        if (OptionLinks.Session is not { } session)
        {
            return marked;
        }

        if (!session.HasJoined(open.Join.Table, open.Join.Action, open.Join.Args))
        {
            session.Submit(open.Join.Table, open.Join.Action, open.Join.Args);
        }

        var args = open.FromDeck
            ? selection.Select(card => SyncArgs.Number(CardIds.IdOf(card)!.Value.Value)).ToList()
            : selection.Select(card => OptionKey.Slot(IndexOf(open.Cards, card) + 1).Value).ToList();
        session.Submit(open.Table, open.FromDeck ? SyncActions.CardsMark : SyncActions.OptionsMark, args, accepted =>
        {
            if (!accepted)
            {
                MainFile.Logger.Warn($"Soul Link's selection of {selection.Count} card(s) on {open.Table} was refused.");
            }
        });
        Views.Refresh("card choice", Refresh);
        return marked;
    }

    /// <summary>Takes the local player out of a linked card choice they won't pick in, unless their pick is already made.</summary>
    private static void Leave(OpenScreen open)
    {
        if (OptionLinks.Session is not { } session || Decision(open)?.CommittedCards is not null)
        {
            return;
        }

        var leave = open.FromDeck ? SyncActions.CardsLeave : SyncActions.OptionsLeave;
        session.Submit(open.Table, leave, [], accepted =>
            MainFile.Logger.Info($"Soul Link {(accepted ? "left" : "couldn't leave")} the card screen {open.Table} without a linked pick."));
    }

    /// <summary>Takes away a screen's close button: a pick decided for everyone can't be backed out of.</summary>
    private static void MakeUncancelable(NCardGridSelectionScreen screen)
    {
        var type = screen.GetType();
        if (AccessTools.Field(type, "_prefs") is { } prefsField && prefsField.GetValue(screen) is CardSelectorPrefs prefs && prefs.Cancelable)
        {
            prefsField.SetValue(screen, prefs with { Cancelable = false });
        }

        if (AccessTools.Field(type, "_closeButton")?.GetValue(screen) is NClickableControl close && GodotObject.IsInstanceValid(close))
        {
            close.Disable();
        }
    }

    private static void CheckHeldLater()
    {
        if (_checkingHeld || Engine.GetMainLoop() is not SceneTree tree)
        {
            return;
        }

        _checkingHeld = true;
        tree.CreateTimer(1).Timeout += () =>
        {
            _checkingHeld = false;
            Schedule();
        };
    }

    /// <summary>Finishes the screen with these cards, as the game does when a pick is complete.</summary>
    private static void Finish(NCardGridSelectionScreen screen, IReadOnlyList<CardModel> cards)
    {
        if (!GodotObject.IsInstanceValid(screen))
        {
            return;
        }

        SetStatus(screen, null);
        CompletionField(screen)?.TrySetResult(cards);
        if (ReferenceEquals(KeepOpen, screen))
        {
            KeepOpen = null;
        }

        if (screen.IsInsideTree())
        {
            NOverlayStack.Instance?.Remove(screen);
        }

        // The log says when a linked screen stays up after its pick, which would leave the player stuck on it.
        if (GodotObject.IsInstanceValid(screen) && screen.IsInsideTree() && !screen.IsQueuedForDeletion())
        {
            MainFile.Logger.Warn($"Soul Link finished a card screen ({screen.GetType().Name}) but it's still open.");
        }
    }

    private static LinkedPick? Decision(OpenScreen open)
    {
        if (OptionLinks.Session is not { } session)
        {
            return null;
        }

        if (open.FromDeck)
        {
            return session.State.Find<CardTable>(open.Table)?.Decision is { } cards && cards.IsParticipant(session.Me)
                ? new LinkedPick(cards.Participants, open, cards, null)
                : null;
        }

        return OptionLinks.DecisionOf(open.Table) is { } slots ? new LinkedPick(slots.Participants, open, null, slots) : null;
    }

    /// <summary>
    /// The linked choice that opened card screens, with the players who made the same choice, and whether its screens
    /// can't be backed out of.
    /// </summary>
    private sealed record ChoiceContext(string Key, string Action, Func<IReadOnlyList<PlayerId>> SameChoice, ulong Since, bool Binding);

    /// <summary>A pick waiting for teammates' screens to open.</summary>
    private sealed record HeldPick(IReadOnlyList<CardModel> Cards, ulong Since);

    /// <summary>The local player's linked card screen.</summary>
    /// <param name="Join">The screen's join, sent when it opens and with picks until the host's acceptance arrives.</param>
    /// <param name="Action">The action the screen came from: a screen opened for it again after backing out rejoins its pick.</param>
    /// <param name="Held">A confirmed pick waiting for teammates' screens.</param>
    /// <param name="HoldStarted">When the player first confirmed a pick, in engine ticks.</param>
    /// <param name="Sending">A pick on its way to the host.</param>
    /// <param name="Sent">The pick the host took as the player's vote or choice.</param>
    /// <param name="Marked">On "choose N" screens, the selection last shared with the host.</param>
    private sealed record OpenScreen(
        NCardGridSelectionScreen Screen,
        string Table,
        bool FromDeck,
        int PickCount,
        IReadOnlyList<CardModel> Cards,
        Func<IReadOnlyList<PlayerId>> SameChoice,
        GatedOp Join,
        string Action,
        HeldPick? Held = null,
        ulong? HoldStarted = null,
        IReadOnlyList<CardModel>? Sending = null,
        IReadOnlyList<CardModel>? Sent = null,
        IReadOnlyList<CardModel>? Marked = null)
    {
        /// <summary>Whether the screen shares the selection before it's confirmed: "choose N" screens.</summary>
        public bool SharesSelection => PickCount > 1;
    }

    /// <summary>
    /// How one card looks on the local player's screen: its state, who picked it or holds them to it, and which
    /// teammates have selected it without confirming.
    /// </summary>
    private sealed record CardView(CardModel Card, OptionState State, IReadOnlyList<PlayerId> Backers, IReadOnlyList<PlayerId> Markers);

    /// <summary>The local copy of a linked card screen's decision, by card id for deck cards or by slot for offered cards.</summary>
    private sealed record LinkedPick(IReadOnlyList<PlayerId> Participants, OpenScreen Open, CardChoiceDecision? Cards, OptionDecision? Slots)
    {
        public IReadOnlyList<CardModel>? CommittedCards
        {
            get
            {
                var me = OptionLinks.Session?.Me ?? default;
                if (Cards?.CommitOf(me) is { } cardCommit)
                {
                    return cardCommit.Choice.Items.Select(id => Open.Cards.FirstOrDefault(card => CardIds.IdOf(card) == id)).OfType<CardModel>().ToList();
                }

                if (Slots?.CommitOf(me) is { } slotCommit)
                {
                    return slotCommit.Choice.Items
                        .Select(key => key.SlotNumber is { } slot && slot <= Open.Cards.Count ? Open.Cards[slot - 1] : null)
                        .OfType<CardModel>()
                        .ToList();
                }

                return null;
            }
        }

        /// <summary>Teammates in the pick who haven't confirmed a pick of their own.</summary>
        public IReadOnlyList<PlayerId> NotPicked(PlayerId me) =>
            Participants.Where(player => player != me && !HasPicked(player)).ToList();

        private bool HasPicked(PlayerId player) =>
            Cards is not null
                ? Cards.VoteOf(player) is not null || Cards.CommitOf(player) is not null
                : Slots is not null && (Slots.VoteOf(player) is not null || Slots.CommitOf(player) is not null);

        public IEnumerable<CardView> Views
        {
            get
            {
                var me = OptionLinks.Session?.Me ?? default;
                foreach (var card in Open.Cards)
                {
                    if (Cards is not null && CardIds.IdOf(card) is { } id)
                    {
                        var view = Cards.ViewOptions(me).FirstOrDefault(entry => entry.Option == id);
                        yield return new CardView(card, view.State, Backers(Cards, me, id, view), Cards.MarkersFor(me, id));
                    }
                    else if (Slots is not null)
                    {
                        var key = OptionKey.Slot(IndexOf(Open.Cards, card) + 1);
                        var view = Slots.ViewOptions(me).FirstOrDefault(entry => entry.Option == key);
                        yield return new CardView(card, view.State, Backers(Slots, me, key, view), Slots.MarkersFor(me, key));
                    }
                }
            }
        }

        private static List<PlayerId> Backers<TAtom>(LinkedChoice<TAtom> decision, PlayerId me, TAtom option, OptionView<TAtom> view)
            where TAtom : notnull
        {
            var backers = new List<PlayerId>();
            if (decision.VoteOf(me)?.Contains(option) == true || decision.CommitOf(me)?.Choice.Contains(option) == true)
            {
                backers.Add(me);
            }

            backers.AddRange(decision.VotersFor(me, option));
            if (view.State == OptionState.Required && view.Because is { } leader && !backers.Contains(leader))
            {
                backers.Add(leader);
            }

            return backers;
        }
    }
}
