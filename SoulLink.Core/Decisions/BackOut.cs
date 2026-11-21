namespace SoulLink.Core.Decisions;

/// <summary>Whether a player can back out of a linked card screen, like Smith's, without picking.</summary>
public static class BackOut
{
    /// <summary>
    /// Whether the screen's Back button is locked: when the pick was bought or otherwise decided for everyone, or, with
    /// everyone agrees, once a teammate shares the pick, since backing out would let their pick go ahead without this
    /// player's say. With first click the first pick decides anyway, so backing out takes nothing from anyone.
    /// </summary>
    /// <param name="binding">Whether the pick was decided for everyone, like a shop purchase's.</param>
    /// <param name="whoDecides">The run's rule for who decides.</param>
    /// <param name="teammatesInPick">Teammates who share the pick: in the same action, or on the same linked screen.</param>
    public static bool IsLocked(bool binding, WhoDecides whoDecides, int teammatesInPick) =>
        binding || (whoDecides == WhoDecides.EveryoneAgrees && teammatesInPick > 0);
}
