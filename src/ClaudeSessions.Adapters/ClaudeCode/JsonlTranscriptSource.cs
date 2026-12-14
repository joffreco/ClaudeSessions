using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.ClaudeCode;

/// <summary>
/// Reads the transcripts Claude Code writes under ~/.claude/projects/&lt;project&gt;/&lt;session&gt;.jsonl.
/// The JSONL format is Claude Code's own and undocumented; everything that depends on it lives
/// in this folder: <see cref="TranscriptLineParser"/> for the syntax of a line,
/// <see cref="ActiveBranch"/> for how lines chain, <see cref="ConversationMapper"/> for what
/// messages mean. Each transcript is read incrementally and kept in memory; for the recent entries,
/// only the end of the file is read and kept. A transcript that did not grow is not mapped again.
/// </summary>
public sealed class JsonlTranscriptSource : ITranscriptSource
{
    /// <summary>How much of the end of a transcript the recent entries are read from.</summary>
    public const long RecentBytes = 1024 * 1024;

    /// <summary>Most lines the recent entries are read from.</summary>
    public const int RecentRecords = 2_000;

    private const string Extension = ".jsonl";

    private readonly string _projectsDirectory;
    private readonly IFileAccess _files;
    private readonly Dictionary<SessionId, Cached> _full = [];
    private readonly Dictionary<SessionId, Cached> _recent = [];
    private readonly object _gate = new();
    private readonly Dictionary<SessionId, SessionId> _continuations = [];

    // Most sessions followed from one to the next, against a loop.
    private const int MaxContinuations = 16;

    // Enough of the end of a transcript to hold its last line when it is a continued-in one.
    private const int ContinuedProbeBytes = 4096;

    // The session named by a continued-in line at the end of a transcript, read from its last bytes only.
    private SessionId? EndsContinued(SessionId session)
    {
        if (Find(session) is not string path || _files.Read(path, -ContinuedProbeBytes, ContinuedProbeBytes) is not { Data.Length: > 0 } end)
        {
            return null;
        }
        ReadOnlySpan<byte> bytes = end.Data.AsSpan().TrimEnd("\r\n"u8);
        ReadOnlyMemory<byte> last = end.Data.AsMemory((bytes.LastIndexOf((byte)'\n') + 1)..bytes.Length);
        return SessionId.TryParse(TranscriptLineParser.ContinuedIn(last), out SessionId next) ? next : null;
    }

    // The session a recorded one was last seen to continue in, followed to the end.
    private SessionId Continued(SessionId session)
    {
        for (int hop = 0; hop < MaxContinuations && _continuations.TryGetValue(session, out SessionId next); hop++)
        {
            session = next;
        }
        return session;
    }

    /// <summary>Creates the source.</summary>
    /// <param name="projectsDirectory">The ~/.claude/projects folder, as Windows sees it.</param>
    /// <param name="files">Where the transcripts are read; the files of this computer by default.</param>
    /// <param name="snapshots">
    /// Where what was read is kept between starts, for a device reading through the bridge; none by default. With
    /// it, only the session last read stays in memory, the others being kept in their snapshot, and the end of a
    /// transcript is not fetched when its snapshot will give the whole at once: the snapshot's tail shows it first.
    /// </param>
    public JsonlTranscriptSource(string projectsDirectory, IFileAccess? files = null, TranscriptSnapshots? snapshots = null)
    {
        _projectsDirectory = projectsDirectory;
        _files = files ?? LocalFileAccess.Instance;
        _snapshots = snapshots;
    }

    private readonly TranscriptSnapshots? _snapshots;

    /// <inheritdoc />
    public Task<Conversation?> ReadAsync(SessionId session)
    {
        return Task.Run(() => Read(session, _full, path => new TranscriptLog(_files, path, snapshots: _snapshots), FullConversation, skipWhenSnapshot: false));
    }

    /// <inheritdoc />
    public Task<Conversation?> ReadRecentAsync(SessionId session)
    {
        return Task.Run(() => Read(session, _recent, path => new TranscriptLog(_files, path, RecentBytes, RecentRecords), RecentConversation, skipWhenSnapshot: true));
    }

    /// <summary>Largest meta file of a subagent read.</summary>
    public const int MaxMetaBytes = 64 * 1024;

    // Most subagent tails kept in memory; the oldest read leaves first.
    private const int MaxAgentTails = 32;

    private readonly Dictionary<string, Cached> _agentFull = [];
    private readonly Dictionary<string, Cached> _agentRecent = [];

    /// <inheritdoc />
    public Task<Conversation?> ReadAgentAsync(SessionId session, string agentId)
    {
        return Task.Run(() => ReadAgent(session, agentId, _agentFull, recent: false));
    }

    /// <inheritdoc />
    public Task<Conversation?> ReadAgentRecentAsync(SessionId session, string agentId)
    {
        return Task.Run(() => ReadAgent(session, agentId, _agentRecent, recent: true));
    }

    /// <inheritdoc />
    public Task<AgentMeta?> ReadAgentMetaAsync(SessionId session, string agentId)
    {
        return Task.Run(() =>
        {
            try
            {
                return AgentPath(session, agentId, ".meta.json") is string path && _files.Read(path, 0, MaxMetaBytes) is { ReachesEnd: true } slice
                    ? AgentMetaReader.Read(slice.Data, slice.LastWrite)
                    : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });
    }

    // A subagent's transcript, read whole or from its end; only the agent whose view is open is kept whole.
    private Conversation? ReadAgent(SessionId session, string agentId, Dictionary<string, Cached> cache, bool recent)
    {
        lock (_gate)
        {
            try
            {
                string key = session + "/" + agentId;
                if (!cache.TryGetValue(key, out Cached? cached) || !cached.Log.Refresh())
                {
                    cache.Remove(key);
                    if (AgentPath(session, agentId, Extension) is not string path)
                    {
                        return null;
                    }
                    TranscriptLog log = recent ? new TranscriptLog(_files, path, RecentBytes, RecentRecords) : new TranscriptLog(_files, path);
                    if (!log.Refresh())
                    {
                        return null;
                    }
                    if (!recent || cache.Count >= MaxAgentTails)
                    {
                        cache.Clear();
                    }
                    cached = new Cached(log);
                    cache[key] = cached;
                }
                if (cached.Conversation is null || cached.Version != cached.Log.Version)
                {
                    IReadOnlyList<Dto.TranscriptRecord> records = cached.Log.Records;
                    IReadOnlyList<Dto.TranscriptRecord> branch = recent ? records : ActiveBranch.Resolve(records, includeSidechain: true);
                    cached.Conversation = new Conversation(session, ConversationMapper.Map(branch, records, includeSidechain: true), [], cached.Log.LastWrite);
                    cached.Version = cached.Log.Version;
                }
                return cached.Conversation;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    // A subagent's files sit in a folder named after the session, beside its transcript:
    // <session>/subagents/agent-<id>.jsonl and .meta.json. The id is checked before it goes into a path.
    private string? AgentPath(SessionId session, string agentId, string extension)
    {
        if (!AgentIds.IsAgentId(agentId) || Find(session) is not string transcript)
        {
            return null;
        }
        char separator = transcript.Contains('\\', StringComparison.Ordinal) ? '\\' : '/';
        return transcript[..^Extension.Length] + separator + "subagents" + separator + "agent-" + agentId + extension;
    }

    private static Conversation FullConversation(SessionId session, TranscriptLog log)
    {
        return new Conversation(session, ConversationMapper.Map(ActiveBranch.Resolve(log.Records), log.Records), ConversationMapper.Skills(log.Records), log.LastWrite, log.QueuedSince, log.Queued);
    }

    // The end of a file holds no whole chain: its lines are taken in file order, without the subagents'.
    private static Conversation RecentConversation(SessionId session, TranscriptLog log)
    {
        return RecentConversation(session, log.Records, log.LastWrite, log.QueuedSince) with { Queued = log.Queued };
    }

    private static Conversation RecentConversation(SessionId session, IReadOnlyList<Dto.TranscriptRecord> records, DateTimeOffset? lastWrite, DateTimeOffset? queuedSince)
    {
        List<Dto.TranscriptRecord> main = [.. records.Where(record => !record.IsSidechain)];
        return new Conversation(session, ConversationMapper.Map(main, records), [], lastWrite, queuedSince);
    }

    private Conversation? Read(SessionId session, Dictionary<SessionId, Cached> cache, Func<string, TranscriptLog> open, Func<SessionId, TranscriptLog, Conversation> map, bool skipWhenSnapshot)
    {
        lock (_gate)
        {
            try
            {
                session = Continued(session);
                // Before a first whole read, the end of the file tells whether the session went on elsewhere: an
                // old transcript of tens of megabytes is then never read at all. Not to a session that has no
                // transcript yet, as one the view of the agents opens: the old one is read until the new one is written.
                for (int hop = 0; !cache.ContainsKey(session) && hop < MaxContinuations && EndsContinued(session) is SessionId moved && moved != session && Find(moved) is not null; hop++)
                {
                    _continuations[session] = moved;
                    session = moved;
                }
                if (_snapshots is not null)
                {
                    // The whole read restores the snapshot: the end comes from its tail, read at once without
                    // fetching anything, or not at all when there is none.
                    if (skipWhenSnapshot && !cache.ContainsKey(session) && Find(session) is string path && _snapshots.Has(path))
                    {
                        return _snapshots.LoadTail(path) is TranscriptTail tail ? RecentConversation(session, tail.Records, tail.LastWrite, null) : null;
                    }
                    Release(cache, session);
                }
                Cached? cached = Log(session, cache, open);
                // A session carried on in a new one, as an automatic compaction does, ends with a continued-in
                // line: the new one is read instead, once its transcript exists, and the old one, no longer written,
                // leaves the memory.
                for (int hop = 0; cached?.Log.ContinuedIn is SessionId next && next != session && hop < MaxContinuations && Find(next) is not null; hop++)
                {
                    _continuations[session] = next;
                    cache.Remove(session);
                    session = next;
                    cached = Log(session, cache, open);
                }
                if (cached is null)
                {
                    return null;
                }
                if (cached.Conversation is null || cached.Version != cached.Log.Version)
                {
                    cached.Conversation = map(session, cached.Log);
                    cached.Version = cached.Log.Version;
                }
                else if (cached.Conversation.LastWrite != cached.Log.LastWrite || cached.Conversation.QueuedSince != cached.Log.QueuedSince
                    || !(cached.Conversation.Queued ?? []).SequenceEqual(cached.Log.Queued))
                {
                    cached.Conversation = cached.Conversation with { LastWrite = cached.Log.LastWrite, QueuedSince = cached.Log.QueuedSince, Queued = cached.Log.Queued };
                }
                return cached.Conversation;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    // Only the session read now stays in memory: the others are written to their snapshot and dropped.
    private static void Release(Dictionary<SessionId, Cached> cache, SessionId kept)
    {
        foreach (SessionId other in cache.Keys.Where(key => key != kept).ToList())
        {
            cache[other].Log.Persist();
            cache.Remove(other);
        }
    }

    private Cached? Log(SessionId session, Dictionary<SessionId, Cached> cache, Func<string, TranscriptLog> open)
    {
        if (cache.TryGetValue(session, out Cached? known))
        {
            if (known.Log.Refresh())
            {
                return known;
            }
            // The file moved or was deleted: look for it again.
            cache.Remove(session);
        }
        string? path = Find(session);
        if (path is null)
        {
            return null;
        }
        TranscriptLog log = open(path);
        if (!log.Refresh())
        {
            return null;
        }
        Cached added = new(log);
        cache[session] = added;
        return added;
    }

    // The project folder is the session's working directory with every / replaced, so the
    // session id alone does not say which folder holds it.
    private string? Find(SessionId session)
    {
        return _files.Find(_projectsDirectory, session + Extension);
    }

    private sealed class Cached(TranscriptLog log)
    {
        public TranscriptLog Log { get; } = log;

        public long Version { get; set; } = -1;

        public Conversation? Conversation { get; set; }
    }
}
