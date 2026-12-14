using ClaudeSessions.Adapters.ClaudeCode;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Adapters;

/// <summary>Picks the reader of a tab's screen after the program the tab runs.</summary>
public static class SessionScreenReaders
{
    /// <summary>Gives the reader of a kind of tab.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>Claude Code's reader, or one that finds nothing on a screen the app does not read.</returns>
    public static ISessionScreenReader Of(TabKind kind)
    {
        return kind == TabKind.Claude ? ClaudeCodeScreenReader.Instance : PlainScreenReader.Instance;
    }
}
