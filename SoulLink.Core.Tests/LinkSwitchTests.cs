namespace SoulLink.Core.Tests;

public class LinkSwitchTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(null, true)]
    public void A_run_is_linked_unless_the_host_says_it_is_not(bool? hostSays, bool linked)
    {
        Assert.Equal(linked, LinkSwitch.ShouldLink(hostSays));
    }

    [Fact]
    public void Off_stops_a_session_still_waiting_for_the_host_rules()
    {
        Assert.Equal(HostWordOutcome.Stop, LinkSwitch.OnHostWord(false, inRun: true, hasSession: true, hasRules: false));
    }

    [Fact]
    public void Off_is_ignored_once_the_host_rules_have_arrived()
    {
        // The rules only come from a host that links the run, so the off must be an older word from the lobby.
        Assert.Equal(HostWordOutcome.Stay, LinkSwitch.OnHostWord(false, inRun: true, hasSession: true, hasRules: true));
    }

    [Fact]
    public void On_starts_a_session_for_a_run_that_started_unlinked()
    {
        Assert.Equal(HostWordOutcome.Start, LinkSwitch.OnHostWord(true, inRun: true, hasSession: false, hasRules: false));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void A_session_that_matches_the_host_stays(bool hostSays, bool hasSession)
    {
        Assert.Equal(HostWordOutcome.Stay, LinkSwitch.OnHostWord(hostSays, inRun: true, hasSession, hasRules: hasSession));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_changes_outside_a_run(bool hostSays)
    {
        Assert.Equal(HostWordOutcome.Stay, LinkSwitch.OnHostWord(hostSays, inRun: false, hasSession: false, hasRules: false));
        Assert.Equal(HostWordOutcome.Stay, LinkSwitch.OnHostWord(hostSays, inRun: false, hasSession: true, hasRules: false));
    }
}
