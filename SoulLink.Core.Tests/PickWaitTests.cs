using SoulLink.Core.Decisions;

namespace SoulLink.Core.Tests;

public class PickWaitTests
{
    [Fact]
    public void Says_who_is_catching_up_and_how_long_it_waits()
    {
        Assert.Equal("Waiting for Ana to catch up (5)", PickWait.Text(["Ana"], 5, []));
    }

    [Fact]
    public void A_teammate_catching_up_comes_before_one_who_has_not_picked()
    {
        Assert.Equal("Waiting for Ana to catch up (2)", PickWait.Text(["Ana"], 2, ["Bo"]));
    }

    [Fact]
    public void Once_the_wait_is_over_says_who_has_not_picked()
    {
        Assert.Equal("Waiting for Bo to pick", PickWait.Text(["Ana"], 0, ["Bo"]));
    }

    [Fact]
    public void Says_nothing_when_waiting_on_nobody()
    {
        Assert.Null(PickWait.Text([], 0, []));
        Assert.Null(PickWait.Text(["Ana"], 0, []));
    }

    [Theory]
    [InlineData(new string[0], "")]
    [InlineData(new[] { "Ana" }, "Ana")]
    [InlineData(new[] { "Ana", "Bo" }, "Ana and Bo")]
    [InlineData(new[] { "Ana", "Bo", "Cy" }, "Ana, Bo and Cy")]
    public void Lists_names_in_a_sentence(string[] names, string expected)
    {
        Assert.Equal(expected, PickWait.Names(names));
    }
}
