using System.Reflection;
using BaseLib.Abstracts;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using SoulLink.Core;
using SoulLink.SoulLinkCode.Net;

namespace SoulLink.SoulLinkCode.Lobby;

/// <summary>
/// Whether co-op runs are played with Soul Link. The host decides, with the toggle next to the lobby's Embark button or
/// in the mod settings, and tells everyone in the lobby, and again when the run starts. Clients show the host's choice
/// and follow it.
/// </summary>
internal static class SoulLinkMode
{
    private static readonly MethodInfo? ListenMethod = AccessTools.Method(typeof(CustomMessageWrapper), "Register");
    private static readonly MethodInfo? StopListeningMethod = AccessTools.Method(typeof(CustomMessageWrapper), "Unregister");

    /// <summary>The connection of the co-op lobby opened last.</summary>
    private static INetGameService? _lobby;

    /// <summary>On the host, whether the run in progress is linked; null outside runs.</summary>
    private static bool? _hostRun;

    /// <summary>What the host last told the lobby, so a change made in the mod settings is sent once.</summary>
    private static bool? _told;

    private static bool _warnedListen;

    /// <summary>On a client, whether the host links runs, or null until the host says.</summary>
    public static bool? HostChoice { get; private set; }

    /// <summary>Raised when the lobby's choice changes, with whether to play the flames lighting or going out.</summary>
    public static event Action<bool>? Changed;

    /// <summary>Whether this peer hosts the lobby opened last.</summary>
    public static bool IsHosting => _lobby is { Type: NetGameType.Host };

    /// <summary>What the lobby's toggle shows: the host's own setting on the host, and what the host said on a client.</summary>
    public static bool? Shown => IsHosting ? SoulLinkConfig.Enabled : HostChoice;

    /// <summary>Called when a co-op lobby screen opens, with the lobby's connection.</summary>
    public static void Opened(INetGameService net)
    {
        _lobby = net;
        HearCustomMessages(net);
        if (net.Type == NetGameType.Host)
        {
            _told = SoulLinkConfig.Enabled;
            return;
        }

        HostChoice = null;
        Ask(net);
    }

    /// <summary>Called when a lobby screen opens for a single-player run.</summary>
    public static void Closed() => _lobby = null;

    /// <summary>Flips the host's choice, from the lobby's toggle.</summary>
    public static void Toggle()
    {
        if (_lobby is not { Type: NetGameType.Host } lobby)
        {
            return;
        }

        SoulLinkConfig.Enabled = !SoulLinkConfig.Enabled;
        SoulLinkConfig.SaveSoon();
        MainFile.Logger.Info($"Soul Link turned {(SoulLinkConfig.Enabled ? "on" : "off")} for the next run.");
        Tell(lobby, SoulLinkConfig.Enabled);
        Changed?.Invoke(true);
    }

    /// <summary>
    /// Called when the mod settings change, in case the host flipped Soul Link there during a lobby. A change during a
    /// run waits for the next one.
    /// </summary>
    public static void SettingsChanged()
    {
        if (_lobby is { Type: NetGameType.Host } lobby
            && RunManager.Instance is not { IsInProgress: true }
            && _told != SoulLinkConfig.Enabled)
        {
            Tell(lobby, SoulLinkConfig.Enabled);
            Changed?.Invoke(true);
        }
    }

    /// <summary>On the host, as a run starts: tells everyone whether it's linked.</summary>
    public static void HostStarting(INetGameService net, bool linked)
    {
        _hostRun = linked;
        Tell(net, linked);
    }

    /// <summary>
    /// On a client, as a run starts: asks the host to say whether it's linked, in case the word from the lobby was missed,
    /// as when rejoining a run.
    /// </summary>
    public static void ClientStarting(INetGameService net) => Ask(net);

    /// <summary>Called when a run ends.</summary>
    public static void RunEnded() => _hostRun = null;

    internal static void Receive(SoulLinkModeMessage message)
    {
        if (message.IsRequest)
        {
            Answer();
        }
        else
        {
            Heard(message.Enabled);
        }
    }

    /// <summary>On the host, answers a client asking whether runs are linked.</summary>
    private static void Answer()
    {
        if (RunManager.Instance is { IsInProgress: true } run && run.NetService is { Type: NetGameType.Host } net)
        {
            Tell(net, _hostRun ?? SoulLinkConfig.Enabled);
        }
        else if (_lobby is { Type: NetGameType.Host } lobby)
        {
            Tell(lobby, SoulLinkConfig.Enabled);
        }
    }

    /// <summary>On a client, follows what the host said.</summary>
    private static void Heard(bool enabled)
    {
        var run = RunManager.Instance;
        var runNet = run is { IsInProgress: true } ? run.NetService : null;
        if (runNet is null ? IsHosting : runNet.Type == NetGameType.Host)
        {
            return;
        }

        var first = HostChoice is null;
        var changed = HostChoice != enabled;
        HostChoice = enabled;
        var session = SoulLinkSession.Current;
        switch (LinkSwitch.OnHostWord(enabled, runNet is { Type: NetGameType.Client }, session is { IsHost: false }, session?.Run is not null))
        {
            case HostWordOutcome.Stop:
                MainFile.Logger.Info("The host is playing this run without Soul Link.");
                SoulLinkSession.Stop();
                break;
            case HostWordOutcome.Start when runNet is not null:
                MainFile.Logger.Info("The host is linking this run, so Soul Link starts here too.");
                SoulLinkSession.Start(runNet);
                break;
        }

        if (changed)
        {
            MainFile.Logger.Info($"The host has Soul Link {(enabled ? "on" : "off")}.");
            Changed?.Invoke(!first);
        }
    }

    private static void Tell(INetGameService net, bool enabled)
    {
        _told = enabled;
        if (net.IsConnected)
        {
            CustomMessageWrapper.Send(new SoulLinkModeMessage { Enabled = enabled }, net);
        }
    }

    private static void Ask(INetGameService net)
    {
        if (net.IsConnected)
        {
            CustomMessageWrapper.Send(new SoulLinkModeMessage { IsRequest = true }, net);
        }
    }

    /// <summary>
    /// BaseLib 3.4.8 means to hear mods' messages in the lobby on both sides but only does on the host, and there twice,
    /// so a client couldn't hear the host's choice. Hearing them again after a reset fixes both. Once the run starts,
    /// BaseLib resets them the same way.
    /// </summary>
    private static void HearCustomMessages(INetGameService net)
    {
        if (ListenMethod is null || StopListeningMethod is null)
        {
            WarnListen("BaseLib's message handler wasn't found");
            return;
        }

        try
        {
            StopListeningMethod.Invoke(null, [net]);
            ListenMethod.Invoke(null, [net]);
        }
        catch (Exception ex) when (ex is TargetInvocationException or ArgumentException or MemberAccessException)
        {
            WarnListen(ex.GetBaseException().Message);
        }
    }

    private static void WarnListen(string why)
    {
        if (_warnedListen)
        {
            return;
        }

        _warnedListen = true;
        MainFile.Logger.Warn($"Soul Link can't hear the host in the lobby ({why}), so clients learn whether a run is linked when it starts.");
    }
}
