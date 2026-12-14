using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Adapters.Transcripts;

namespace ClaudeSessions.Adapters.ClaudeCode;

/// <summary>
/// Reads the field of Claude Code (2.1) on its screen: the rows between two rules, the first one starting with
/// <c>❯</c>, or with <c>!</c> in shell mode. What an empty field shows is faint and left out of what it holds: a hint
/// (<c>Try "…"</c>, « Press up to edit queued messages ») or the prompt Claude Code suggests after a turn, which Tab
/// takes into the field.
/// </summary>
public static partial class ClaudePromptField
{
    /// <summary>The hint an empty field shows while messages wait in Claude Code's queue.</summary>
    public const string QueuedHint = "Press up to edit queued messages";

    /// <summary>What the field holds.</summary>
    /// <param name="screen">The screen of the session.</param>
    /// <returns>The text typed, on several lines when it has them, prefixed by <c>!</c> in shell mode; empty when
    /// nothing is typed; null when no field shows, under a menu for instance.</returns>
    public static string? Read(TerminalScreen screen)
    {
        return Rows(screen, withFaint: false) is (string rows, bool shell) ? Typed(rows, shell) : null;
    }

    /// <summary>The prompt Claude Code suggests in its empty field after a turn, drawn faint until Tab takes it.</summary>
    /// <param name="screen">The screen of the session.</param>
    /// <returns>The suggestion; null when the field holds text, shows only a hint, is in shell mode, or does not show.</returns>
    public static string? Suggestion(TerminalScreen screen)
    {
        if (Read(screen) is not "" || Rows(screen, withFaint: true) is not (string shown, false))
        {
            return null;
        }
        string faint = Spaces(shown);
        return faint.Length == 0 || Hint().IsMatch(faint) || faint.StartsWith(QueuedHint, System.StringComparison.Ordinal) ? null : faint;
    }

    // The text of the field's rows, joined as typed, with or without its faint cells; null when no field shows.
    private static (string Rows, bool Shell)? Rows(TerminalScreen screen, bool withFaint)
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
                lines.Add(screen.Line(end, withFaint));
                end++;
            }
            if (end == screen.Rows)
            {
                return null;
            }
            List<string> text = [lines[0].Length > 2 ? lines[0][2..] : "", .. lines.Skip(1).Select(line => line.Length > 2 ? line[2..] : line.TrimStart())];
            return (string.Join('\n', text), first.StartsWith('!'));
        }
        return null;
    }

    // What the field holds, from its rows without their faint cells.
    private static string Typed(string rows, bool shell)
    {
        string typed = Spaces(rows);
        // Should the faint attribute be lost on the way, the hint of an empty field still reads as empty.
        if (!shell && Hint().IsMatch(typed))
        {
            return "";
        }
        return shell ? ("! " + typed).TrimEnd() : typed;
    }

    // Claude Code writes a no-break space after the prompt mark.
    private static string Spaces(string text)
    {
        return text.Replace('\u00a0', ' ').Trim();
    }

    [System.Text.RegularExpressions.GeneratedRegex("^Try \"[^\"\\n]*(\"|…)?$")]
    private static partial System.Text.RegularExpressions.Regex Hint();

    // A rule of the field: a row of box lines, possibly with a label in it.
    private static bool IsRule(string line)
    {
        return line.Length >= 20 && line.StartsWith("──", System.StringComparison.Ordinal) && line.Count(c => c == '─') >= line.Length * 4 / 5;
    }
}
