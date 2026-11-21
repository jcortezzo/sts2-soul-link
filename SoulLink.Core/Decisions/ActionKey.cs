using System.Text.RegularExpressions;

namespace SoulLink.Core.Decisions;

/// <summary>Names the action a linked card screen comes from, so a screen opened for it again can find its pick.</summary>
public static class ActionKey
{
    /// <summary>An event page's choice number at the end of its table.</summary>
    private static readonly Regex EventChoiceNumber = new(@"(/(?:group-)?event/[^/|]+)/\d+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The action behind a linked choice, the same however many times it's taken: an event page numbers each choice
    /// made on it, so taking the same option again after backing out of its card screen is a new choice with the same
    /// action. Campfires, shops and other tables have no such number.
    /// </summary>
    /// <param name="table">The linked choice's table, like "act 0 coord (3, 0) room 0/event/INITIAL/1".</param>
    /// <param name="option">The option taken, like "slot:1" or "SMITH".</param>
    public static string Of(string table, string option) => $"{EventChoiceNumber.Replace(table, "$1")}|{option}";
}
