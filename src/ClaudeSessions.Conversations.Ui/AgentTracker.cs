using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Follows the subagents of the shown session, reading as little as their state allows, the phone reading through
/// the bridge. The session's own transcript, read anyway, gives every signal but an agent's meta and its own
/// records. An agent is read once when first seen and once more after each signal that names it; then, while it
/// runs, its tail on each tick, with its meta until that says it finished (at most <see cref="MaxReadsPerTick"/> agents, the others in turn); stopped by silence
/// or by a resumed session's notice, every <see cref="StoppedPeriod"/>, until its last record is a day old; done,
/// killed or stopped by the user, not again until a signal names it. An agent that ended before the last turn is
/// never shown, so never read; those that may still run are read first, the newest first.
/// </summary>
internal sealed class AgentTracker
{
    /// <summary>Most agents whose files are read on one tick.</summary>
    public const int MaxReadsPerTick = 10;

    /// <summary>How often an agent taken as stopped without a definite signal is read again.</summary>
    public static readonly TimeSpan StoppedPeriod = TimeSpan.FromSeconds(30);

    /// <summary>How old an agent's last record may be before it is no longer read at all.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(24);

    private readonly Dictionary<string, Known> _known = new(StringComparer.Ordinal);
    private SessionId? _session;
    private int _turn;

    /// <summary>Reads what is due and tells where each agent stands.</summary>
    /// <param name="transcripts">Where the agents' files are read.</param>
    /// <param name="main">The shown session's conversation.</param>
    /// <param name="sessionAlive">Whether the session still runs.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The agents to show.</returns>
    public async Task<IReadOnlyList<AgentRun>> UpdateAsync(ITranscriptSource transcripts, Conversation main, bool sessionAlive, DateTimeOffset now)
    {
        if (_session != main.Session)
        {
            _known.Clear();
            _session = main.Session;
        }
        Dictionary<string, int> named = SignalCounts(main, out Dictionary<string, int> firstIndex);
        int lastTurn = LastPromptIndex(main);
        List<string> due = [.. named.Keys
            .Where(id => firstIndex[id] >= lastTurn || !EndedForSure(main, id, _known.GetValueOrDefault(id)?.Meta))
            .Where(id => IsDue(id, named[id], main, sessionAlive, now))
            .OrderBy(id => EndedForSure(main, id, _known.GetValueOrDefault(id)?.Meta))
            .ThenByDescending(id => firstIndex[id])];
        foreach (string id in Rotate(due).Take(MaxReadsPerTick))
        {
            Known known = _known.TryGetValue(id, out Known? before) ? before : new Known();
            // The meta is read again while it does not say the agent finished: should Claude Code hand its end in a
            // form the transcript reader misses, the meta still tells it.
            if (known.Meta is not { Finished: true } || known.Signals != named[id])
            {
                known.Meta = await transcripts.ReadAgentMetaAsync(main.Session, id).ConfigureAwait(true) ?? known.Meta;
            }
            known.Own = await transcripts.ReadAgentRecentAsync(main.Session, id).ConfigureAwait(true) ?? known.Own;
            known.Signals = named[id];
            known.ReadAt = now;
            _known[id] = known;
        }
        Dictionary<string, AgentMeta> metas = _known.Where(pair => pair.Value.Meta is not null).ToDictionary(pair => pair.Key, pair => pair.Value.Meta!, StringComparer.Ordinal);
        return AgentRuns.Of(main, metas, id => _known.GetValueOrDefault(id)?.Own, sessionAlive, now);
    }

    /// <summary>Gives what is known of an agent, for the header of its conversation.</summary>
    /// <param name="agentId">The agent's id.</param>
    /// <returns>Its meta; null when not read.</returns>
    public AgentMeta? MetaOf(string agentId)
    {
        return _known.GetValueOrDefault(agentId)?.Meta;
    }

    // An agent is read when first seen, when a new signal names it, while it runs, and now and then while it is taken
    // as stopped without a definite signal.
    private bool IsDue(string id, int signals, Conversation main, bool sessionAlive, DateTimeOffset now)
    {
        if (!_known.TryGetValue(id, out Known? known) || known.Signals != signals)
        {
            return true;
        }
        AgentRun run = AgentRuns.Run(main, id, known.Meta, known.Own, sessionAlive, now);
        DateTimeOffset? lastRecord = known.Own?.Entries.Select(entry => entry.Timestamp).LastOrDefault(at => at is not null);
        if (lastRecord is DateTimeOffset last && now - last > GiveUpAfter)
        {
            return false;
        }
        return run.State switch
        {
            AgentRunState.Running => true,
            AgentRunState.Stopped when !EndedForSure(main, id, known.Meta) => now - known.ReadAt >= StoppedPeriod,
            _ => false,
        };
    }

    // Done, killed or stopped by the user: a signal says so, and only a later one can change it.
    private static bool EndedForSure(Conversation main, string id, AgentMeta? meta)
    {
        IReadOnlyList<AgentSignal> signals = AgentSignals.Of(main, id, meta, null);
        AgentSignal? last = signals.Count > 0 ? signals[^1] : null;
        return last?.Kind is AgentSignalKind.Completed or AgentSignalKind.Killed or AgentSignalKind.StoppedByUser;
    }

    // How many entries of the session's conversation name each agent: a new one makes it due.
    private static Dictionary<string, int> SignalCounts(Conversation main, out Dictionary<string, int> firstIndex)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        firstIndex = new(StringComparer.Ordinal);
        for (int index = 0; index < main.Entries.Count; index++)
        {
            IEnumerable<string> ids = main.Entries[index] switch
            {
                AssistantMessage reply => reply.Blocks.OfType<ToolCall>().SelectMany(call => new[] { call.AgentId, call.MessagedAgentId }).OfType<string>(),
                Notice { AgentIds: { } named } => named,
                AgentMessage { AgentId: { } id } => [id],
                _ => [],
            };
            foreach (string id in ids)
            {
                counts[id] = counts.GetValueOrDefault(id) + 1;
                firstIndex.TryAdd(id, index);
            }
        }
        return counts;
    }

    // Where the last turn starts, as the list counts it: the last prompt.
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

    // The agents due, starting a little further each tick, so that beyond the cap each gets its turn.
    private IEnumerable<string> Rotate(List<string> due)
    {
        if (due.Count <= MaxReadsPerTick)
        {
            return due;
        }
        int start = _turn++ % due.Count;
        return due.Skip(start).Concat(due.Take(start));
    }

    // What was last read of an agent.
    private sealed class Known
    {
        public AgentMeta? Meta { get; set; }

        public Conversation? Own { get; set; }

        public int Signals { get; set; } = -1;

        public DateTimeOffset ReadAt { get; set; }
    }
}
