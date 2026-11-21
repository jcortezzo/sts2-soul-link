namespace SoulLink.Core.Decisions;

/// <summary>
/// What a confirmed card pick is waiting for, as the card screen's prompt shows it, so a wait never looks like the
/// screen froze.
/// </summary>
public static class PickWait
{
    /// <summary>
    /// The prompt for a pick that's waiting, or null if it isn't waiting on anyone.
    /// </summary>
    /// <param name="catchingUp">Teammates in the same action whose card screens haven't opened yet.</param>
    /// <param name="secondsLeft">How much longer the pick waits for them before it goes ahead without them.</param>
    /// <param name="notPicked">Teammates on the screen who haven't confirmed a pick of their own.</param>
    public static string? Text(IReadOnlyList<string> catchingUp, int secondsLeft, IReadOnlyList<string> notPicked)
    {
        if (catchingUp.Count > 0 && secondsLeft > 0)
        {
            return $"Waiting for {Names(catchingUp)} to catch up ({secondsLeft})";
        }

        return notPicked.Count > 0 ? $"Waiting for {Names(notPicked)} to pick" : null;
    }

    /// <summary>Names in a sentence: "Ana", "Ana and Bo", "Ana, Bo and Cy".</summary>
    public static string Names(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
    };
}
