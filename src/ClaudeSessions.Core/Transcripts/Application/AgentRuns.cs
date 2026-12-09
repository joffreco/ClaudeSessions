using System;
using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// Tells where each subagent of a session stands, from the latest of its signals (<see cref="AgentSignals"/>) and of
/// its own records. No verdict is final: an agent killed or stopped can be resumed, one that completed can be sent a
/// message and run again. Claude Code writes an agent's last records, its meta and its report within a few tens of
/// milliseconds of its end's notice, in no fixed order, so a record counts as later than an end only when it comes
/// more than <see cref="EndTolerance"/> after it.
/// </summary>
public static class AgentRuns
{
    /// <summary>How much later than an end an agent's own record must come to tell that it runs again.</summary>
    public static readonly TimeSpan EndTolerance = TimeSpan.FromSeconds(5);

    /// <summary>Lists the subagents to show for a session.</summary>
    /// <param name="main">The conversation of the session, or its last entries.</param>
    /// <param name="metas">The meta files read, by agent id.</param>
    /// <param name="agent">An agent's own conversation, or its last entries; null when not read.</param>
    /// <param name="sessionAlive">Whether the session still runs; an agent awaiting a tool is not taken as stopped while it does.</param>
    /// <param name="now">The current time.</param>
    /// <returns>Every agent running, then the others of the last turn, in the order they first appear.</returns>
    public static IReadOnlyList<AgentRun> Of(Conversation main, IReadOnlyDictionary<string, AgentMeta> metas, Func<string, Conversation?> agent, bool sessionAlive, DateTimeOffset now)
    {
        int lastTurn = LastPromptIndex(main);
        List<AgentRun> runs = [];
        foreach ((string id, int firstIndex) in Mentioned(main))
        {
            AgentRun run = Run(main, id, metas.GetValueOrDefault(id), agent(id), sessionAlive, now);
            if (run.State == AgentRunState.Running || firstIndex >= lastTurn)
            {
                runs.Add(run);
            }
        }
        return runs;
    }

    /// <summary>Tells where one subagent stands.</summary>
    /// <param name="main">The conversation of the session, or its last entries.</param>
    /// <param name="agentId">The agent's id.</param>
    /// <param name="meta">Its meta file; null when not read.</param>
    /// <param name="own">Its own conversation, or its last entries; null when not read.</param>
    /// <param name="sessionAlive">Whether the session still runs.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The agent as the list shows it.</returns>
    public static AgentRun Run(Conversation main, string agentId, AgentMeta? meta, Conversation? own, bool sessionAlive, DateTimeOffset now)
    {
        DateTimeOffset? lastActivity = own?.Entries.Where(IsRecord).Select(entry => entry.Timestamp).LastOrDefault(at => at is not null);
        IReadOnlyList<AgentSignal> signals = AgentSignals.Of(main, agentId, meta, lastActivity);
        DateTimeOffset? startedAt = signals.FirstOrDefault(signal => signal.Kind == AgentSignalKind.Launched)?.At
            ?? own?.Entries.Select(entry => entry.Timestamp).FirstOrDefault(at => at is not null);
        AgentRunState state = StateOf(signals, lastActivity, own, startedAt, sessionAlive, now);
        DateTimeOffset? end = state == AgentRunState.Running ? now : lastActivity;
        TimeSpan? elapsed = startedAt is DateTimeOffset start && end is DateTimeOffset stop && stop >= start ? stop - start : null;
        int tokens = own?.Entries.OfType<AssistantMessage>().Sum(reply => reply.OutputTokens) ?? 0;
        return new AgentRun(agentId, meta?.AgentType ?? "", meta?.Description ?? "", state, startedAt, elapsed, tokens);
    }

    private static AgentRunState StateOf(IReadOnlyList<AgentSignal> signals, DateTimeOffset? lastActivity, Conversation? own, DateTimeOffset? startedAt, bool sessionAlive, DateTimeOffset now)
    {
        AgentSignal? end = signals.LastOrDefault(signal => IsEnd(signal.Kind));
        DateTimeOffset? reopened = signals.LastOrDefault(signal => signal.Kind is AgentSignalKind.Launched or AgentSignalKind.Messaged)?.At;
        DateTimeOffset? lastMessaged = signals.LastOrDefault(signal => signal.Kind == AgentSignalKind.Messaged)?.At;
        bool activeAfterEnd = end is null || (lastActivity is DateTimeOffset active && active > end.At + EndTolerance) || (reopened is DateTimeOffset open && open > end.At);
        if (activeAfterEnd)
        {
            DateTimeOffset? lastSign = Latest(lastActivity, reopened ?? startedAt);
            bool stale = lastSign is DateTimeOffset sign && now - sign > TurnActivity.StaleAfter;
            return stale && (!AwaitsTool(own) || !sessionAlive) ? AgentRunState.Stopped : AgentRunState.Running;
        }
        return end!.Kind switch
        {
            AgentSignalKind.Completed => AgentRunState.Done,
            AgentSignalKind.Resumed => signals.Any(signal => signal.Kind == AgentSignalKind.Completed
                && (lastActivity is not DateTimeOffset active || signal.At + EndTolerance >= active)
                && (lastMessaged is not DateTimeOffset messaged || signal.At > messaged))
                ? AgentRunState.Done
                : AgentRunState.Stopped,
            _ => AgentRunState.Stopped,
        };
    }

    private static bool IsEnd(AgentSignalKind kind)
    {
        return kind is AgentSignalKind.Completed or AgentSignalKind.Killed or AgentSignalKind.Resumed or AgentSignalKind.StoppedByUser;
    }

    // A record the agent wrote itself: its prompt or one of its replies.
    private static bool IsRecord(ConversationEntry entry)
    {
        return entry is UserPrompt or AssistantMessage;
    }

    private static bool AwaitsTool(Conversation? own)
    {
        return own?.Entries.OfType<AssistantMessage>().LastOrDefault()?.Blocks.OfType<ToolCall>().LastOrDefault() is { Result: null };
    }

    private static DateTimeOffset? Latest(DateTimeOffset? first, DateTimeOffset? second)
    {
        return first is null ? second : second is null ? first : first > second ? first : second;
    }

    // Every agent id the conversation names, with the index of the entry that first names it: a launch, a message
    // sent to it, a notice or a report of it. On the phone only the end of the transcript is read, so an agent
    // launched before it shows from the first entry that names it.
    private static IEnumerable<(string Id, int Index)> Mentioned(Conversation main)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        for (int index = 0; index < main.Entries.Count; index++)
        {
            foreach (string id in IdsOf(main.Entries[index]).Where(seen.Add))
            {
                yield return (id, index);
            }
        }
    }

    private static IEnumerable<string> IdsOf(ConversationEntry entry)
    {
        return entry switch
        {
            AssistantMessage reply => reply.Blocks.OfType<ToolCall>().SelectMany(call => new[] { call.AgentId, call.MessagedAgentId }).OfType<string>(),
            Notice { AgentIds: { } ids } => ids,
            AgentMessage { AgentId: { } id } => [id],
            _ => [],
        };
    }

    private static int LastPromptIndex(Conversation main)
    {
        for (int index = main.Entries.Count - 1; index >= 0; index--)
        {
            if (main.Entries[index] is UserPrompt)
            {
                return index;
            }
        }
        return 0;
    }
}
