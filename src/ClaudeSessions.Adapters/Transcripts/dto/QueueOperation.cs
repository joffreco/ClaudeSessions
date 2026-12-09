using System;

namespace ClaudeSessions.Adapters.Transcripts.Dto;

/// <summary>
/// A change Claude Code made to its queue of messages typed while it was busy, read from a queue-operation line:
/// a message is queued while a turn or a command such as /compact runs, and leaves the queue once Claude Code takes it.
/// </summary>
/// <param name="Operation">What happened: <see cref="Enqueue"/>, <see cref="Dequeue"/>, <see cref="Remove"/> or <see cref="PopAll"/>.</param>
/// <param name="Timestamp">When it happened; null when the line has none.</param>
/// <param name="Content">The message queued or removed; null when the line has none, as for a dequeue.</param>
internal sealed record QueueOperation(string Operation, DateTimeOffset? Timestamp, string? Content = null)
{
    /// <summary>A message joins the queue.</summary>
    public const string Enqueue = "enqueue";

    /// <summary>The oldest message leaves the queue to start a turn.</summary>
    public const string Dequeue = "dequeue";

    /// <summary>A message leaves the queue, handed to the turn under way or taken back by the user.</summary>
    public const string Remove = "remove";

    /// <summary>Every message leaves the queue at once.</summary>
    public const string PopAll = "popAll";
}
