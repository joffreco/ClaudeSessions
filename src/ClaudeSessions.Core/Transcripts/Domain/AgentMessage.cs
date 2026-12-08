using System;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>
/// A message another agent sent the session, which Claude Code records as a user line: the report of a subagent
/// it delegated to, or a message from another Claude session. Not the user's words.
/// </summary>
/// <param name="Timestamp">When it was recorded.</param>
/// <param name="Sender">The name of the session that sent it; empty for a subagent's report.</param>
/// <param name="Text">The message, without its frame.</param>
public sealed record AgentMessage(DateTimeOffset? Timestamp, string Sender, string Text) : ConversationEntry(Timestamp);
