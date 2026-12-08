using System.Collections.Generic;
using System.Linq;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// Reads the field of Claude Code (2.1) on its screen: the rows between two rules, the first one starting with
/// <c>❯</c>, or with <c>!</c> in shell mode. The hint shown in an empty field is faint, and left out.
/// </summary>
public static partial class ClaudePromptField
{
    /// <summary>What the field holds.</summary>
    /// <param name="screen">The screen of the session.</param>
    /// <returns>The text typed, on several lines when it has them, prefixed by <c>!</c> in shell mode; empty when
    /// nothing is typed; null when no field shows, under a menu for instance.</returns>
    public static string? Read(TerminalScreen screen)
    {
        for (int row = screen.Rows - 2; row >= 1; row--)
        {
            string first = screen.Line(row);
            if (!(first.StartsWith('❯') || first.StartsWith('!')) || !IsRule(screen.Line(row - 1)))
            {
                continue;
            }
            List<string> lines = [];
            int end = row;
            while (end < screen.Rows && !IsRule(screen.Line(end)))
            {
                lines.Add(screen.Line(end, withFaint: false));
                end++;
            }
            if (end == screen.Rows)
            {
                return null;
            }
            bool shell = first.StartsWith('!');
            List<string> text = [lines[0].Length > 2 ? lines[0][2..] : "", .. lines.Skip(1).Select(line => line.Length > 2 ? line[2..] : line.TrimStart())];
            string typed = string.Join('\n', text).Replace(' ', ' ').Trim();
            // Should the faint attribute be lost on the way, the hint of an empty field still reads as empty.
            if (!shell && Hint().IsMatch(typed))
            {
                return "";
            }
            return shell ? ("! " + typed).TrimEnd() : typed;
        }
        return null;
    }

    [System.Text.RegularExpressions.GeneratedRegex("^Try \"[^\"\\n]*(\"|…)?$")]
    private static partial System.Text.RegularExpressions.Regex Hint();

    // A rule of the field: a row of box lines, possibly with a label in it.
    private static bool IsRule(string line)
    {
        return line.Length >= 20 && line.StartsWith("──", System.StringComparison.Ordinal) && line.Count(c => c == '─') >= line.Length * 4 / 5;
    }
}
