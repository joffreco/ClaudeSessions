using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Adapters;

/// <summary>Writes and reads the <c>kind</c> of a tab in workspace.json, the one place that knows its strings.</summary>
internal static class TabKindCodec
{
    // Kept as written by older versions, which named the local model's tabs after Ministral.
    private const string Ministral = "ministral";

    /// <summary>Gives the string saved for a kind of tab.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The string; null for a Claude Code session, which saves no kind.</returns>
    public static string? Write(TabKind kind)
    {
        return kind == TabKind.Ministral ? Ministral : null;
    }

    /// <summary>Gives the kind of tab a saved string names.</summary>
    /// <param name="text">The saved string, or null when there is none.</param>
    /// <returns>The kind; a Claude Code session for none or for a kind this version does not know, as before the field existed.</returns>
    public static TabKind Read(string? text)
    {
        return text == Ministral ? TabKind.Ministral : TabKind.Claude;
    }
}
