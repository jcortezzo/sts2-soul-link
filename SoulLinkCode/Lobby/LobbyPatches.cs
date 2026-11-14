using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Blitz;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.DailyRun;
using MegaCrit.Sts2.Core.Nodes.Screens.Dread;
using SoulLink.SoulLinkCode.Ui;

namespace SoulLink.SoulLinkCode.Lobby;

/// <summary>
/// Puts the Soul Link toggle next to the Embark button when a co-op lobby opens: standard, Blitz, Dread, daily and
/// custom runs, and the screens for loading a saved co-op run. Single-player screens don't get one.
/// </summary>
[HarmonyPatch]
internal static class LobbyPatches
{
    private static readonly Type[] StartScreens =
    [
        typeof(NCharacterSelectScreen),
        typeof(NBlitzScreen),
        typeof(NDreadScreen),
        typeof(NDailyRunScreen),
        typeof(NCustomRunScreen),
    ];

    private static readonly Type[] LoadScreens =
    [
        typeof(NMultiplayerLoadGameScreen),
        typeof(NDailyRunLoadScreen),
        typeof(NCustomRunLoadScreen),
    ];

    private static readonly string[] StartMethods = ["InitializeMultiplayerAsHost", "InitializeMultiplayerAsClient", "InitializeSingleplayer"];

    private static readonly string[] LoadMethods = ["InitializeAsHost", "InitializeAsClient"];

    /// <summary>The screens' Embark buttons, which some screens call their confirm button.</summary>
    private static readonly string[] ButtonFields = ["_embarkButton", "_confirmButton"];

    private static readonly Dictionary<Type, FieldInfo?> ButtonFieldOf = [];

    private static IEnumerable<MethodBase> TargetMethods()
    {
        var targets = StartScreens.SelectMany(screen => StartMethods.Select(name => (screen, name)))
            .Concat(LoadScreens.SelectMany(screen => LoadMethods.Select(name => (screen, name))));
        foreach (var (screen, name) in targets)
        {
            if (AccessTools.DeclaredMethod(screen, name) is { } method)
            {
                yield return method;
            }
            else
            {
                MainFile.Logger.Warn($"Soul Link can't put its toggle on {screen.Name}: {name} wasn't found.");
            }
        }
    }

    [HarmonyPostfix]
    private static void Opened(Node __instance, object[] __args) => Guard.Run("show the Soul Link toggle", () =>
    {
        var button = ButtonOf(__instance);
        if (__args.Length > 0 && __args[0] is INetGameService net && net.Type.IsMultiplayer())
        {
            SoulLinkMode.Opened(net);
            if (button is not null)
            {
                LobbyToggle.Attach(button);
            }
            else
            {
                MainFile.Logger.Warn($"Soul Link couldn't find the Embark button on {__instance.GetType().Name}.");
            }

            return;
        }

        SoulLinkMode.Closed();
        LobbyToggle.Detach(button);
    });

    private static NConfirmButton? ButtonOf(Node screen)
    {
        var type = screen.GetType();
        if (!ButtonFieldOf.TryGetValue(type, out var field))
        {
            field = ButtonFields.Select(name => AccessTools.Field(type, name)).FirstOrDefault(found => found?.FieldType == typeof(NConfirmButton));
            ButtonFieldOf[type] = field;
        }

        return field?.GetValue(screen) as NConfirmButton;
    }
}

/// <summary>Fades the toggle and flames with the Embark button as it slides in and out.</summary>
[HarmonyPatch(typeof(NConfirmButton))]
internal static class ConfirmButtonPatches
{
    [HarmonyPatch("OnEnable")]
    [HarmonyPostfix]
    private static void Enabled(NConfirmButton __instance) => Guard.Run("show the Soul Link toggle", () => LobbyToggle.Follow(__instance));

    [HarmonyPatch("OnDisable")]
    [HarmonyPostfix]
    private static void Disabled(NConfirmButton __instance) => Guard.Run("hide the Soul Link toggle", () => LobbyToggle.Follow(__instance));
}
