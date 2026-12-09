using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>Reads what a Claude Code session said and did, from wherever Claude Code keeps it.</summary>
public interface ITranscriptSource
{
    /// <summary>Reads the active branch of a session, as it stands now. Calling again reads only what was added since.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The conversation, or null when the session has no transcript yet.</returns>
    Task<Conversation?> ReadAsync(SessionId session);

    /// <summary>
    /// Reads the last entries of a session only, cheaply enough to call for every tab every second, to tell
    /// whether Claude is working (see <see cref="Application.TurnActivity"/>). Calling again reads only what was added since.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <returns>The last entries, in file order, or null when the session has no transcript yet.</returns>
    Task<Conversation?> ReadRecentAsync(SessionId session);

    /// <summary>Reads the whole conversation of one of a session's subagents. Calling again reads only what was added since.</summary>
    /// <param name="session">The session that launched it.</param>
    /// <param name="agentId">The agent's id; anything but <see cref="AgentIds.IsAgentId"/>'s shape reads nothing.</param>
    /// <returns>Its conversation, or null when it has no transcript.</returns>
    Task<Conversation?> ReadAgentAsync(SessionId session, string agentId);

    /// <summary>Reads the last entries of a subagent's conversation only, for its state, time and tokens.</summary>
    /// <param name="session">The session that launched it.</param>
    /// <param name="agentId">The agent's id; anything but <see cref="AgentIds.IsAgentId"/>'s shape reads nothing.</param>
    /// <returns>Its last entries, or null when it has no transcript.</returns>
    Task<Conversation?> ReadAgentRecentAsync(SessionId session, string agentId);

    /// <summary>Reads what Claude Code keeps beside a subagent's transcript.</summary>
    /// <param name="session">The session that launched it.</param>
    /// <param name="agentId">The agent's id; anything but <see cref="AgentIds.IsAgentId"/>'s shape reads nothing.</param>
    /// <returns>Its meta, or null when it has none.</returns>
    Task<AgentMeta?> ReadAgentMetaAsync(SessionId session, string agentId);
}
