using System;
using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>
/// What Conversations shows of a session after a rewind. Claude Code writes nothing to the transcript on
/// <c>/rewind</c>: the old branch stays until the next message, which hangs off the point chosen. So the view cuts
/// the conversation at that point itself, as long as the transcript has not moved on since.
/// </summary>
public sealed class RewindCuts
{
    private readonly Dictionary<TabId, Cut> _cuts = [];

    /// <summary>The user's messages of a conversation, where a rewind can go back to, the first one first.</summary>
    /// <param name="entries">The conversation's entries.</param>
    /// <returns>Each message with its position among the entries.</returns>
    public static IReadOnlyList<(int Entry, UserPrompt Prompt)> PromptsOf(IReadOnlyList<ConversationEntry> entries)
    {
        List<(int Entry, UserPrompt Prompt)> prompts = [];
        for (int index = 0; index < entries.Count; index++)
        {
            if (entries[index] is UserPrompt prompt)
            {
                prompts.Add((index, prompt));
            }
        }
        return prompts;
    }

    /// <summary>Records a rewind done to before an entry of the conversation as it was read.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="session">The session the conversation belongs to.</param>
    /// <param name="keep">How many entries stay: the position of the message gone back to.</param>
    /// <param name="read">The whole conversation, as read when the rewind was done.</param>
    public void Record(TabId tabId, SessionId session, int keep, IReadOnlyList<ConversationEntry> read)
    {
        if (read.Count > 0)
        {
            _cuts[tabId] = new Cut(session, keep, read.Count, read[^1].Timestamp);
        }
    }

    /// <summary>The entries to show: all of them, or those before the message a rewind went back to.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="session">The session read.</param>
    /// <param name="entries">The whole conversation, as just read.</param>
    /// <returns>The entries to show; the cut is forgotten once the transcript moved on or the session changed.</returns>
    public IReadOnlyList<ConversationEntry> Apply(TabId tabId, SessionId session, IReadOnlyList<ConversationEntry> entries)
    {
        if (!_cuts.TryGetValue(tabId, out Cut? cut))
        {
            return entries;
        }
        if (cut.Session == session && entries.Count == cut.Count && entries[^1].Timestamp == cut.LastTimestamp)
        {
            return [.. entries.Take(cut.Keep)];
        }
        _cuts.Remove(tabId);
        return entries;
    }

    /// <summary>Tells whether the view of a tab is cut by a rewind, so that a part of the transcript would show the old branch.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True while a cut holds.</returns>
    public bool Holds(TabId tabId)
    {
        return _cuts.ContainsKey(tabId);
    }

    private sealed record Cut(SessionId Session, int Keep, int Count, DateTimeOffset? LastTimestamp);
}
