using System;
using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// Tells from a conversation whether Claude is working: a turn runs from the last prompt, or from the first reply
/// after the last end when a background agent's notice started it, until Claude Code
/// marks its end, the model stops because it is done, or the user interrupts it. A session whose process died
/// mid-turn never marks the end, so a turn with no write for <see cref="StaleAfter"/> and no tool awaited is
/// taken as over.
/// </summary>
public static class TurnActivity
{
    /// <summary>How long a turn may go without a write to the transcript, no tool awaited, before it is taken as over.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(10);

    /// <summary>Reads the turn under way.</summary>
    /// <param name="conversation">The conversation, or its last entries.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The turn under way; null when Claude is not working.</returns>
    public static TurnProgress? Of(Conversation? conversation, DateTimeOffset now)
    {
        if (conversation is null || conversation.Entries.Count == 0)
        {
            return null;
        }
        int start = StartOf(conversation);
        if (start < 0 || conversation.Entries[^1] is AssistantMessage { EndsTurn: true })
        {
            return null;
        }
        AssistantMessage[] replies = [.. conversation.Entries.Skip(start).OfType<AssistantMessage>()];
        string? running = replies.LastOrDefault()?.Blocks.OfType<ToolCall>().LastOrDefault(call => call.Result is null)?.Name;
        if (running is null && conversation.LastWrite is DateTimeOffset written && now - written > StaleAfter)
        {
            return null;
        }
        return new TurnProgress(conversation.Entries[start].Timestamp, replies.Sum(reply => reply.OutputTokens), running);
    }

    /// <summary>
    /// Tells whether Claude Code holds a message in its queue: one typed while it was busy, as during a /compact that
    /// writes nothing until it ends, is taken in later. A queue left untouched for <see cref="StaleAfter"/>, by a
    /// session that died, no longer counts.
    /// </summary>
    /// <param name="conversation">The conversation, or its last entries.</param>
    /// <param name="now">The current time.</param>
    /// <returns>True while a message waits in the queue.</returns>
    public static bool HoldsQueuedMessage(Conversation? conversation, DateTimeOffset now)
    {
        return conversation?.QueuedSince is DateTimeOffset since && now - since <= StaleAfter;
    }

    /// <summary>
    /// Gets the messages the user typed that wait in Claude Code's queue, to be shown until Claude Code takes them. A
    /// queue still counts while a turn runs, however long ago it was filled; otherwise not past <see cref="StaleAfter"/>.
    /// </summary>
    /// <param name="conversation">The conversation, or its last entries.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The messages, oldest first; empty when none waits.</returns>
    public static IReadOnlyList<string> QueuedMessages(Conversation? conversation, DateTimeOffset now)
    {
        if (conversation?.Queued is not { Count: > 0 } queued)
        {
            return [];
        }
        return HoldsQueuedMessage(conversation, now) || Of(conversation, now) is not null ? queued : [];
    }

    /// <summary>
    /// Finds where the running turn starts: the last prompt, or, when an end comes later, the first reply after that
    /// end, a background agent's notice starting a turn that the transcript records without a prompt.
    /// </summary>
    /// <param name="conversation">The conversation, or its last entries.</param>
    /// <returns>The index of the turn's first entry; -1 when no turn runs.</returns>
    private static int StartOf(Conversation conversation)
    {
        int firstReply = -1;
        for (int index = conversation.Entries.Count - 1; index >= 0; index--)
        {
            switch (conversation.Entries[index])
            {
                // Another agent's message starts a turn as the user's does.
                case UserPrompt or AgentMessage:
                    return index;
                case TurnEnd:
                    return firstReply;
                case AssistantMessage:
                    firstReply = index;
                    break;
            }
        }
        return -1;
    }
}
