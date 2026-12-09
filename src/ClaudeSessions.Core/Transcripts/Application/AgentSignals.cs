using System;
using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// Lists the moments of a subagent's life that its session's transcript and its meta file tell, in time order: its
/// launch, the messages sent to it, the notices of its end (completed, killed, or stopped when a session resumed),
/// its report handed back, a foreground call's result, and the flags of its meta.
/// </summary>
public static class AgentSignals
{
    /// <summary>The status a task notice gives a subagent that completed.</summary>
    public const string CompletedStatus = "completed";

    /// <summary>The status a task notice gives a subagent that was killed.</summary>
    public const string KilledStatus = "killed";

    /// <summary>The status a resumed session's notice gives a subagent that did not finish before the previous one ended.</summary>
    public const string StoppedStatus = "stopped";

    /// <summary>Lists a subagent's signals.</summary>
    /// <param name="main">The conversation of the session that launched it, or its last entries.</param>
    /// <param name="agentId">The agent's id.</param>
    /// <param name="meta">Its meta file; null when not read.</param>
    /// <param name="lastActivity">When it last wrote a record of its own; null when unknown. A foreground call's result
    /// is dated then, the line that carries it having no date of its own in the conversation.</param>
    /// <returns>The signals, oldest first.</returns>
    public static IReadOnlyList<AgentSignal> Of(Conversation main, string agentId, AgentMeta? meta, DateTimeOffset? lastActivity)
    {
        List<AgentSignal> signals = [];
        foreach (ConversationEntry entry in main.Entries)
        {
            if (entry.Timestamp is not DateTimeOffset at)
            {
                continue;
            }
            switch (entry)
            {
                case AssistantMessage reply:
                    foreach (ToolCall call in reply.Blocks.OfType<ToolCall>())
                    {
                        AddCall(signals, call, agentId, at, lastActivity);
                    }
                    break;
                case Notice { AgentIds: { } named, AgentStatus: { } status } when named.Contains(agentId, StringComparer.Ordinal):
                    if (KindOf(status) is AgentSignalKind kind)
                    {
                        signals.Add(new AgentSignal(at, kind));
                    }
                    break;
                case AgentMessage message when message.AgentId == agentId:
                    signals.Add(new AgentSignal(at, AgentSignalKind.Completed));
                    break;
            }
        }
        if (meta is { Finished: true })
        {
            signals.Add(new AgentSignal(meta.WrittenAt, AgentSignalKind.Completed));
        }
        if (meta is { StoppedByUser: true })
        {
            signals.Add(new AgentSignal(meta.WrittenAt, AgentSignalKind.StoppedByUser));
        }
        return [.. signals.OrderBy(signal => signal.At)];
    }

    /// <summary>Gives the end a notice tells.</summary>
    /// <param name="status">The notice's status.</param>
    /// <returns>The signal; null for a status that tells no agent's end.</returns>
    public static AgentSignalKind? KindOf(string status)
    {
        return status switch
        {
            CompletedStatus => AgentSignalKind.Completed,
            KilledStatus => AgentSignalKind.Killed,
            StoppedStatus => AgentSignalKind.Resumed,
            _ => null,
        };
    }

    // A call that started the agent, and, in the foreground, ended with its result; or a message sent to it.
    private static void AddCall(List<AgentSignal> signals, ToolCall call, string agentId, DateTimeOffset at, DateTimeOffset? lastActivity)
    {
        if (call.AgentId == agentId)
        {
            signals.Add(new AgentSignal(at, AgentSignalKind.Launched));
            if (!call.AgentInBackground && call.Result is not null)
            {
                signals.Add(new AgentSignal(lastActivity is DateTimeOffset last && last > at ? last : at, AgentSignalKind.Completed));
            }
        }
        if (call.MessagedAgentId == agentId)
        {
            signals.Add(new AgentSignal(at, AgentSignalKind.Messaged));
        }
    }
}
