using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// Makes a terminal's screen fit a narrow view, such as a phone's, at a readable size: the blank rows above the
/// content go, the rules drawn across the whole width are shortened, and the long runs of spaces that push text to
/// the right edge, before it or inside the row, are cut short. The menus of Claude Code, aligned on the left, keep their shape.
/// </summary>
public static partial class TerminalText
{
    // How long a rule stays, in characters, and how many spaces a long run keeps.
    private const int RuleLength = 24;
    private const int KeptSpaces = 3;

    /// <summary>The screen's rows, made to fit a narrow view.</summary>
    /// <param name="view">The screen.</param>
    /// <returns>The rows, the blank ones above the content left out.</returns>
    public static IReadOnlyList<string> Compact(TerminalView view)
    {
        List<string> lines = [.. view.Lines.SkipWhile(line => line.Trim().Length == 0)];
        for (int index = 0; index < lines.Count; index++)
        {
            string line = lines[index].TrimEnd();
            lines[index] = IsRule(line) ? new string(line.TrimStart()[0], RuleLength) : LongSpaces().Replace(FarIndent().Replace(line, "  "), new string(' ', KeptSpaces));
        }
        return lines;
    }

    // A row drawn with box lines only, such as the rules around the field of Claude Code.
    private static bool IsRule(string line)
    {
        string trimmed = line.Trim();
        return trimmed.Length > RuleLength && trimmed.All(c => c is '─' or '━' or '═' or '-');
    }

    // An indentation so deep that it only pushes the text to the right edge.
    [GeneratedRegex(@"^ {20,}")]
    private static partial Regex FarIndent();

    // Past the indentation, a run longer than what is kept.
    [GeneratedRegex(@"(?<=\S) {4,}")]
    private static partial Regex LongSpaces();
}
