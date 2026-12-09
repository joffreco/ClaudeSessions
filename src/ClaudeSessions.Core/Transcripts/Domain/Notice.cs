using System;
using System.Collections.Generic;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>A message Claude Code added to the conversation, such as the end of a background task.</summary>
/// <param name="Timestamp">When it was added.</param>
/// <param name="Text">The message.</param>
/// <param name="AgentIds">For the end of background tasks, the subagents it names, by id; empty otherwise, a shell's or a workflow's end included.</param>
/// <param name="AgentStatus">For such an end, what became of them: completed, killed or stopped; null otherwise.</param>
public sealed record Notice(DateTimeOffset? Timestamp, string Text, IReadOnlyList<string>? AgentIds = null, string? AgentStatus = null) : ConversationEntry(Timestamp);
