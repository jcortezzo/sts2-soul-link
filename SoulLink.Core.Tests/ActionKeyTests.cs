using SoulLink.Core.Decisions;

namespace SoulLink.Core.Tests;

public class ActionKeyTests
{
    [Fact]
    public void Taking_an_event_option_again_is_the_same_action()
    {
        Assert.Equal(
            ActionKey.Of("act 0 coord (3, 0) room 0/event/INITIAL/1", "slot:1"),
            ActionKey.Of("act 0 coord (3, 0) room 0/event/INITIAL/2", "slot:1"));
        Assert.Equal("act 0 coord (3, 0) room 0/event/INITIAL|slot:1", ActionKey.Of("act 0 coord (3, 0) room 0/event/INITIAL/1", "slot:1"));
    }

    [Fact]
    public void A_group_event_page_drops_its_number_too()
    {
        Assert.Equal("act 1 coord (2, 4) room 0/group-event/VOTE|slot:2", ActionKey.Of("act 1 coord (2, 4) room 0/group-event/VOTE/3", "slot:2"));
    }

    [Fact]
    public void Other_options_pages_and_rooms_are_other_actions()
    {
        var neow = ActionKey.Of("act 0 coord (3, 0) room 0/event/INITIAL/1", "slot:1");
        Assert.NotEqual(neow, ActionKey.Of("act 0 coord (3, 0) room 0/event/INITIAL/1", "slot:2"));
        Assert.NotEqual(neow, ActionKey.Of("act 0 coord (3, 0) room 0/event/SECOND/1", "slot:1"));
        Assert.NotEqual(neow, ActionKey.Of("act 0 coord (4, 1) room 0/event/INITIAL/1", "slot:1"));
    }

    [Theory]
    [InlineData("act 0 coord (6, 6) room 0/campfire", "SMITH", "act 0 coord (6, 6) room 0/campfire|SMITH")]
    [InlineData("act 0 coord (2, 3) room 0/blitz-start", "cards", "act 0 coord (2, 3) room 0/blitz-start|cards")]
    public void Tables_without_a_choice_number_stay_as_they_are(string table, string option, string expected)
    {
        Assert.Equal(expected, ActionKey.Of(table, option));
    }
}
