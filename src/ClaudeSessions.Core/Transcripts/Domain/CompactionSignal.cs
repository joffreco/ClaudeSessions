using System;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>
/// A compaction Claude Code started in a tab's session, as its <c>PreCompact</c> hook told: Claude Code writes nothing to
/// the transcript until a compaction ends.
/// </summary>
/// <param name="Started">When the compaction started, on the clock of the transcript's own timestamps.</param>
/// <param name="Automatic">True when Claude Code started it on its own, false for a <c>/compact</c> typed by the user.</param>
public sealed record CompactionSignal(DateTimeOffset Started, bool Automatic);
