using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// The sessions of the tabs that chat with the local model, as the tabs were last read, so that their
/// conversation is read from ollama-connector's files instead of Claude Code's. Safe across threads.
/// </summary>
public sealed class MinistralSessions
{
    private readonly object _gate = new();
    private HashSet<SessionId> _sessions = [];

    /// <summary>Keeps the sessions of the Ministral tabs among those read.</summary>
    /// <param name="tabs">All the tabs, as just read.</param>
    public void Track(IEnumerable<ConversationTab> tabs)
    {
        HashSet<SessionId> sessions = [.. tabs.Where(tab => tab.Kind == TabKind.Ministral).Select(tab => tab.Session)];
        lock (_gate)
        {
            _sessions = sessions;
        }
    }

    /// <summary>Tells whether a session is that of a Ministral tab.</summary>
    /// <param name="session">The session.</param>
    /// <returns>True for a Ministral tab's session.</returns>
    public bool Contains(SessionId session)
    {
        lock (_gate)
        {
            return _sessions.Contains(session);
        }
    }
}
