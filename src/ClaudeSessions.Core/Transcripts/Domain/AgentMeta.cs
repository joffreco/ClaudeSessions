using System;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>What Claude Code keeps beside a subagent's transcript, in its <c>.meta.json</c> file.</summary>
/// <param name="AgentType">Its kind, such as general-purpose or the skill it runs; empty when the file has none.</param>
/// <param name="Description">What it was asked to do, in a few words; empty when the file has none.</param>
/// <param name="Model">The model it runs on; null when the file has none.</param>
/// <param name="Finished">True once it ended; Claude Code writes it then, so it is absent while the agent runs.</param>
/// <param name="StoppedByUser">True when the user stopped it; rare, the notice of its end being the usual signal.</param>
/// <param name="WrittenAt">When the file was last written, the time its flags count from.</param>
public sealed record AgentMeta(string AgentType, string Description, string? Model, bool Finished, bool StoppedByUser, DateTimeOffset WrittenAt);
