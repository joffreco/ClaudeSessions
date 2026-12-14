using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// Reads a session's conversation where its tab keeps it: ollama-connector's files for a tab chatting with the local
/// model, Claude Code's transcripts for the others, which thus cost no extra read.
/// </summary>
public sealed class TabKindTranscriptSource : ITranscriptSource
{
    private readonly MinistralSessions _ministralSessions;
    private readonly ITranscriptSource _claude;
    private readonly ITranscriptSource _ministral;

    /// <summary>Creates the source.</summary>
    /// <param name="ministralSessions">The sessions of the Ministral tabs.</param>
    /// <param name="claude">Reads Claude Code's transcripts.</param>
    /// <param name="ministral">Reads ollama-connector's conversations.</param>
    public TabKindTranscriptSource(MinistralSessions ministralSessions, ITranscriptSource claude, ITranscriptSource ministral)
    {
        _ministralSessions = ministralSessions;
        _claude = claude;
        _ministral = ministral;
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
        return _ministralSessions.Contains(session) ? _ministral : _claude;
    }
}
