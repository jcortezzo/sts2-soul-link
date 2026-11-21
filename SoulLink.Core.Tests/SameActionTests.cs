using SoulLink.Core.Decisions;

namespace SoulLink.Core.Tests;

public class SameActionTests
{
    [Fact]
    public void Different_options_in_the_same_slot_are_different_actions()
    {
        // Neow: one player's first option transforms a card, the other's gives a relic and opens no card screen.
        Assert.False(SameAction.Matches("NEOW.pages.INITIAL.options.NEW_LEAF", "NEOW.pages.INITIAL.options.BOOMING_CONCH"));
    }

    [Fact]
    public void The_same_option_is_the_same_action()
    {
        Assert.True(SameAction.Matches("NEOW.pages.INITIAL.options.NEW_LEAF", "NEOW.pages.INITIAL.options.NEW_LEAF"));
    }

    [Theory]
    [InlineData(null, "NEOW.pages.INITIAL.options.NEW_LEAF")]
    [InlineData("NEOW.pages.INITIAL.options.NEW_LEAF", null)]
    [InlineData("", "")]
    [InlineData(null, null)]
    public void Unknown_options_count_as_the_same(string? mine, string? theirs)
    {
        Assert.True(SameAction.Matches(mine, theirs));
    }
}
