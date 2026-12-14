using System.Collections.Generic;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// The kind of program each session runs in, as the tabs were last read, so that its conversation is read
/// where that program keeps it. Safe across threads.
/// </summary>
public sealed class SessionKinds
{
    private readonly object _gate = new();
    private Dictionary<SessionId, TabKind> _kinds = [];

    /// <summary>Keeps the kind of each tab's session among those read.</summary>
    /// <param name="tabs">All the tabs, as just read.</param>
    public void Track(IEnumerable<ConversationTab> tabs)
    {
        Dictionary<SessionId, TabKind> kinds = [];
        foreach (ConversationTab tab in tabs)
        {
            kinds[tab.Session] = tab.Kind;
        }
        lock (_gate)
        {
            _kinds = kinds;
        }
    }

    /// <summary>Gives the kind of program a session runs in.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The kind of its tab; Claude Code for a session no tab runs.</returns>
    public TabKind Of(SessionId session)
    {
        lock (_gate)
        {
            return _kinds.TryGetValue(session, out TabKind kind) ? kind : TabKind.Claude;
        }
    }
}
