using System;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>A subagent of a session, as the list of agents shows it.</summary>
/// <param name="AgentId">Its id, the name of its transcript.</param>
/// <param name="AgentType">Its kind, such as general-purpose or the skill it runs; empty when unknown.</param>
/// <param name="Description">What it was asked to do, in a few words; empty when unknown.</param>
/// <param name="State">Where it stands.</param>
/// <param name="StartedAt">When it was launched; null when neither its launch nor its first record was read.</param>
/// <param name="Elapsed">How long it has run, or ran; null when its start is unknown.</param>
/// <param name="OutputTokens">Tokens it wrote, as far as its transcript was read.</param>
public sealed record AgentRun(string AgentId, string AgentType, string Description, AgentRunState State, DateTimeOffset? StartedAt, TimeSpan? Elapsed, int OutputTokens);
