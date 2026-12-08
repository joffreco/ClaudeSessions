using System;

namespace ClaudeSessions.Core.Domain;

/// <summary>
/// Tells whether the prompt of a session that finished its turn may hold a draft, from what the user typed
/// and when the turn started and ended. Without a reliable sight of the prompt, any typing after the send
/// that started the turn counts as a draft, and so does a turn the session started on its own after typing.
/// </summary>
public static class TurnGuard
{
    /// <summary>Longest delay between the send typed by the user and the start of the turn it launches.</summary>
    public static readonly TimeSpan SendDelay = TimeSpan.FromSeconds(2);

    /// <summary>Tells whether the prompt is surely empty, so that ending the session loses no draft.</summary>
    /// <param name="lastTyping">Last write that may have changed the prompt; <see cref="DateTimeOffset.MinValue"/> when none since the launch.</param>
    /// <param name="turnStart">When the last turn started; null when no start was seen since the launch.</param>
    /// <param name="idleSince">When the last turn ended; null when no end was seen since the launch.</param>
    /// <returns>True when nothing was typed since the launch, or when the last typing was the send that started the last turn.</returns>
    public static bool AllowsSleep(DateTimeOffset lastTyping, DateTimeOffset? turnStart, DateTimeOffset? idleSince)
    {
        if (idleSince is not DateTimeOffset ended || lastTyping >= ended)
        {
            return false;
        }
        if (lastTyping == DateTimeOffset.MinValue)
        {
            return true;
        }
        return turnStart is DateTimeOffset started && started <= ended && lastTyping <= started && started - lastTyping < SendDelay;
    }
}
