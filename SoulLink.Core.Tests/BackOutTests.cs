using SoulLink.Core.Decisions;

namespace SoulLink.Core.Tests;

public class BackOutTests
{
    [Fact]
    public void With_everyone_agrees_a_teammate_in_the_pick_locks_it()
    {
        Assert.True(BackOut.IsLocked(binding: false, WhoDecides.EveryoneAgrees, teammatesInPick: 1));
    }

    [Fact]
    public void Alone_in_the_pick_you_can_back_out()
    {
        Assert.False(BackOut.IsLocked(binding: false, WhoDecides.EveryoneAgrees, teammatesInPick: 0));
    }

    [Fact]
    public void With_first_click_teammates_dont_lock_it()
    {
        Assert.False(BackOut.IsLocked(binding: false, WhoDecides.FirstClick, teammatesInPick: 2));
    }

    [Theory]
    [InlineData(WhoDecides.EveryoneAgrees, 0)]
    [InlineData(WhoDecides.FirstClick, 0)]
    [InlineData(WhoDecides.FirstClick, 1)]
    public void A_pick_decided_for_everyone_is_always_locked(WhoDecides whoDecides, int teammates)
    {
        Assert.True(BackOut.IsLocked(binding: true, whoDecides, teammates));
    }
}
