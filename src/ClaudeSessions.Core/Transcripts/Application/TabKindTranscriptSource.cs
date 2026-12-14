using System.Collections.Generic;
using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// Reads a session's conversation where the program of its tab keeps it, with one source per kind of tab.
/// A session of a kind without a source of its own reads Claude Code's transcripts, which thus cost no extra read.
/// </summary>
public sealed class TabKindTranscriptSource : ITranscriptSource
{
    private readonly SessionKinds _kinds;
    private readonly ITranscriptSource _claude;
    private readonly IReadOnlyDictionary<TabKind, ITranscriptSource> _others;

    /// <summary>Creates the source.</summary>
    /// <param name="kinds">The kind of each tab's session.</param>
    /// <param name="claude">Reads Claude Code's transcripts.</param>
    /// <param name="others">Reads the conversations of the other kinds of tab.</param>
    public TabKindTranscriptSource(SessionKinds kinds, ITranscriptSource claude, IReadOnlyDictionary<TabKind, ITranscriptSource> others)
    {
        _kinds = kinds;
        _claude = claude;
        _others = others;
    }

    /// <inheritdoc />
    public Task<Conversation?> ReadAsync(SessionId session)
    {
        return Of(session).ReadAsync(session);
    }

    /// <inheritdoc />
    public Task<Conversation?> ReadRecentAsync(SessionId session)
    {
        return Of(session).ReadRecentAsync(session);
    }

    /// <inheritdoc />
    public Task<Conversation?> ReadAgentAsync(SessionId session, string agentId)
    {
        return Of(session).ReadAgentAsync(session, agentId);
    }

    /// <inheritdoc />
    public Task<Conversation?> ReadAgentRecentAsync(SessionId session, string agentId)
    {
        return Of(session).ReadAgentRecentAsync(session, agentId);
    }

    /// <inheritdoc />
    public Task<AgentMeta?> ReadAgentMetaAsync(SessionId session, string agentId)
    {
        return Of(session).ReadAgentMetaAsync(session, agentId);
    }

    private ITranscriptSource Of(SessionId session)
    {
        return _others.TryGetValue(_kinds.Of(session), out ITranscriptSource? source) ? source : _claude;
    }
}
