namespace SoulLink.Core.Decisions;

/// <summary>
/// Whether a teammate who took the same slot is doing the same thing, so a card screen it opens links with theirs.
/// Players often have different things in the same slot: at Neow one player's first option transforms a card while
/// another's gives a relic, and only the first opens a card screen. A card screen waits a few seconds for teammates'
/// screens to open, so counting a teammate doing something else would leave the player waiting for a screen that
/// never comes.
/// </summary>
public static class SameAction
{
    /// <summary>
    /// Whether two players' things in a slot are the same, by an id like an event option's text key. When either isn't
    /// known they're taken to be the same, which at worst costs that short wait.
    /// </summary>
    public static bool Matches(string? mine, string? theirs) =>
        string.IsNullOrEmpty(mine) || string.IsNullOrEmpty(theirs) || string.Equals(mine, theirs, StringComparison.Ordinal);
}
