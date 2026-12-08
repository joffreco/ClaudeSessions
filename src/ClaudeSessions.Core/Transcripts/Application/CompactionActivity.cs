using System;
using System.Linq;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// Tells whether a compaction the hook signalled is still under way. The hook removes its signal when the compaction
/// ends, but a compaction that is blocked, fails or is cancelled may leave it: the signal then stops counting at the
/// first conversation entry written after it started (the compaction marker, the <c>/compact</c> output, a prompt or
/// a reply; a message queued meanwhile is not an entry), or after <see cref="MaxAge"/>.
/// </summary>
public static class CompactionActivity
{
    /// <summary>
    /// How long a signal counts at most: almost twice the longest compaction measured, 171 s over 267 of them.
    /// </summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    /// <summary>Tells whether a compaction is under way.</summary>
    /// <param name="signal">The hook's signal, or null when there is none.</param>
    /// <param name="conversation">The conversation of the same session, or its last entries; null when unknown.</param>
    /// <param name="now">The current time.</param>
    /// <returns>True while the compaction runs.</returns>
    public static bool IsUnderWay(CompactionSignal? signal, Conversation? conversation, DateTimeOffset now)
    {
        return signal is not null
            && now - signal.Started < MaxAge
            && !(conversation?.Entries.Any(entry => entry.Timestamp > signal.Started) ?? false);
    }

    /// <summary>How long a compaction has run, never less than zero when the clocks of WSL and the reader differ.</summary>
    /// <param name="signal">The compaction.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The time elapsed since it started.</returns>
    public static TimeSpan Elapsed(CompactionSignal signal, DateTimeOffset now)
    {
        TimeSpan elapsed = now - signal.Started;
        return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
    }
}
