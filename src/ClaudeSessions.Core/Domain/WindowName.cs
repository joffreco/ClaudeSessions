using System.Globalization;
using System.Linq;
using System.Text;

namespace ClaudeSessions.Core.Domain;

/// <summary>The name the user gives a window, shown instead of its number.</summary>
public static class WindowName
{
    /// <summary>Longest name kept, in characters as the user sees them.</summary>
    public const int MaxLength = 40;

    /// <summary>Cleans a name typed by the user or read from a file.</summary>
    /// <param name="name">The name as given.</param>
    /// <returns>
    /// The name on one line, control characters turned to spaces, spaces collapsed, trimmed, and cut at
    /// <see cref="MaxLength"/> characters; null when nothing is left, which means the window has no name.
    /// </returns>
    public static string? Normalize(string? name)
    {
        if (name is null)
        {
            return null;
        }
        string spaced = string.Join(' ', new string([.. name.Select(character => char.IsControl(character) ? ' ' : character)])
            .Split(' ', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries));
        string trimmed = CutAt(spaced.Trim(), MaxLength).TrimEnd();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static string CutAt(string text, int length)
    {
        StringInfo info = new(text);
        if (info.LengthInTextElements <= length)
        {
            return text;
        }
        StringBuilder kept = new();
        TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(text);
        for (int count = 0; count < length && elements.MoveNext(); count++)
        {
            kept.Append(elements.GetTextElement());
        }
        return kept.ToString();
    }
}
