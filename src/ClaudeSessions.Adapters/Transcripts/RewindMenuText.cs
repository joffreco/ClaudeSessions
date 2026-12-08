using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// Reads the <c>/rewind</c> menu of Claude Code (2.1) in what its terminal writes, to drive it by keys. The terminal
/// output is reduced to its visible characters without any space, since the screen is drawn in pieces with cursor
/// moves in between: <c>1. Restore code and conversation</c> reads <c>1.Restorecodeandconversation</c>.
/// </summary>
public static partial class RewindMenuText
{
    /// <summary>The heading of the list of messages, written when the menu opens.</summary>
    public const string ListShown = "Restorethecodeand/orconversation";

    /// <summary>The last choice of the second screen, written once the screen of choices is drawn.</summary>
    public const string ChoicesShown = "Nevermind";

    // How many visible characters of a message are compared: the menu quotes the message on lines of its own,
    // which a narrow terminal breaks; the first line holds at least that many.
    private const int MessageKeyLength = 24;

    /// <summary>Reduces terminal output to its visible characters, without escape sequences, spaces or box rules.</summary>
    /// <param name="output">What the terminal wrote.</param>
    /// <returns>The visible characters.</returns>
    public static string Visible(string output)
    {
        string text = Escapes().Replace(output, "");
        StringBuilder visible = new(text.Length);
        foreach (char c in text.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && c != '│'))
        {
            visible.Append(c);
        }
        return visible.ToString();
    }

    /// <summary>Reduces terminal output to readable text, for a journal: no escape sequences, runs of spaces and controls made one space.</summary>
    /// <param name="output">What the terminal wrote.</param>
    /// <param name="maxLength">Most characters kept, from the end.</param>
    /// <returns>The text.</returns>
    public static string Readable(string output, int maxLength)
    {
        string text = Escapes().Replace(output, " ");
        StringBuilder readable = new(text.Length);
        foreach (char c in text)
        {
            bool blank = char.IsWhiteSpace(c) || char.IsControl(c);
            if (!blank || (readable.Length > 0 && readable[^1] != ' '))
            {
                readable.Append(blank ? ' ' : c);
            }
        }
        string result = readable.ToString().Trim();
        return result.Length <= maxLength ? result : result[^maxLength..];
    }

    /// <summary>The start of a message as the menu quotes it, to check that the menu points at the chosen message.</summary>
    /// <param name="prompt">The message.</param>
    /// <returns>Its first visible characters.</returns>
    public static string MessageKey(string prompt)
    {
        string visible = Visible(prompt.Split('\n')[0]);
        return visible.Length <= MessageKeyLength ? visible : visible[..MessageKeyLength];
    }

    /// <summary>The key of the choice that makes this restore on the screen of choices, the last time it was drawn.</summary>
    /// <param name="visible">The visible characters written since the screen of choices opened.</param>
    /// <param name="mode">The restore wanted.</param>
    /// <returns>Its number, or null when the menu does not offer it.</returns>
    public static char? ChoiceKey(string visible, RewindMode mode)
    {
        Regex choice = mode switch
        {
            RewindMode.CodeAndConversation => CodeAndConversationChoice(),
            RewindMode.Code => CodeChoice(),
            _ => ConversationChoice(),
        };
        MatchCollection matches = choice.Matches(visible);
        return matches.Count == 0 ? null : matches[^1].Groups["key"].Value[0];
    }

    /// <summary>The question of the plan dialog, written when it is drawn.</summary>
    public const string PlanShown = "Wouldyouliketoproceed";

    /// <summary>The key that approves a plan in the plan dialog, the last time it was drawn.</summary>
    /// <param name="visible">The visible characters of the dialog.</param>
    /// <param name="autoMode">True for « Yes, and use auto mode », false for « Yes, manually approve edits ».</param>
    /// <returns>Its number; the first « Yes » when the wanted one is not offered; null when no « Yes » shows.</returns>
    public static char? PlanApprovalKey(string visible, bool autoMode)
    {
        Regex wanted = autoMode ? AutoApproval() : ManualApproval();
        MatchCollection matches = wanted.Matches(visible);
        if (matches.Count == 0)
        {
            matches = AnyApproval().Matches(visible);
        }
        return matches.Count == 0 ? null : matches[^1].Groups["key"].Value[0];
    }

    [GeneratedRegex(@"(?<key>[1-9])\.Yes,anduseautomode")]
    private static partial Regex AutoApproval();

    [GeneratedRegex(@"(?<key>[1-9])\.Yes,manually")]
    private static partial Regex ManualApproval();

    [GeneratedRegex(@"(?<key>[1-9])\.Yes")]
    private static partial Regex AnyApproval();

    [GeneratedRegex(@"\x1b(?:\[[0-9;?<>=]*[ -/]*[@-~]|\][^\x07\x1b]*(?:\x07|\x1b\\)|[()][0-9A-Za-z]|[ -/]*[0-~])")]
    private static partial Regex Escapes();

    [GeneratedRegex(@"(?<key>[1-9])\.Restorecodeandconversation")]
    private static partial Regex CodeAndConversationChoice();

    [GeneratedRegex(@"(?<key>[1-9])\.Restorecode(?!and)")]
    private static partial Regex CodeChoice();

    [GeneratedRegex(@"(?<key>[1-9])\.Restoreconversation")]
    private static partial Regex ConversationChoice();
}
