namespace SoulLink.Core;

/// <summary>What a client does when the host says whether the run it's in is linked.</summary>
public enum HostWordOutcome
{
    /// <summary>Nothing changes.</summary>
    Stay,

    /// <summary>Stop the session that's still waiting for the host's rules: the host isn't linking this run.</summary>
    Stop,

    /// <summary>Start a session: the host is linking this run, but this client started it unlinked.</summary>
    Start,
}

/// <summary>
/// Whether a co-op run is played with Soul Link. The host decides in the lobby and tells everyone, and tells them again
/// when the run starts. A client that hasn't heard from the host links the run, as every run was linked before the
/// host could choose, so a host on an older version still gets a linked run.
/// </summary>
public static class LinkSwitch
{
    /// <summary>Whether to link a run that's starting.</summary>
    /// <param name="hostSays">Whether the host links runs, or null if this peer hasn't heard.</param>
    public static bool ShouldLink(bool? hostSays) => hostSays != false;

    /// <summary>What a client does when the host says whether runs are linked.</summary>
    /// <param name="hostSays">Whether the host links runs.</param>
    /// <param name="inRun">Whether this client is in a co-op run.</param>
    /// <param name="hasSession">Whether this client has a Soul Link session for that run.</param>
    /// <param name="hasRules">
    /// Whether that session has the host's rules. Only a host that links the run sends them, so a session that has
    /// them is linked whatever an older word from the lobby says.
    /// </param>
    public static HostWordOutcome OnHostWord(bool hostSays, bool inRun, bool hasSession, bool hasRules)
    {
        if (!inRun)
        {
            return HostWordOutcome.Stay;
        }

        if (hostSays)
        {
            return hasSession ? HostWordOutcome.Stay : HostWordOutcome.Start;
        }

        return hasSession && !hasRules ? HostWordOutcome.Stop : HostWordOutcome.Stay;
    }
}
