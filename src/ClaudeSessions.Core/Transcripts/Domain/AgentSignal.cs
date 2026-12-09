using System;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>One moment in a subagent's life, with when it happened.</summary>
/// <param name="At">When it happened.</param>
/// <param name="Kind">What happened.</param>
public sealed record AgentSignal(DateTimeOffset At, AgentSignalKind Kind);
