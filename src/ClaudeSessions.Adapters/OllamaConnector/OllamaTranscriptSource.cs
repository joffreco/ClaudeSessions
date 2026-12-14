using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.OllamaConnector;

/// <summary>
/// Reads the conversations ollama-connector (ollama-local repo) keeps under ~/ministral/.conversations/&lt;session&gt;.jsonl, one JSON
/// line per message: {"role":"user","text","at"} for the owner's, and for the model's the same with "duration_ms" and
/// "interrupted", and {"role":"summary","text","at"} where the conversation was compacted, the model then reading the
/// summary in place of the messages before it. Each file is read incrementally and kept in memory; one that shrank, set aside by /clear, is read
/// again from its start. While the model answers, the text written so far is in &lt;session&gt;.partial.json
/// ({"text","at"}), shown as a reply that does not end its turn yet. A tab chatting with the local model has no subagent.
/// </summary>
public sealed class OllamaTranscriptSource : ITranscriptSource
{
    // Most bytes read at once, under the bridge's limit.
    private const int ChunkBytes = 1024 * 1024;

    // The first bytes kept of a file: its first line, with the first message and when it was sent.
    private const int HeadBytes = 256;

    // Beside the conversation, the reply being written.
    private const string DraftExtension = ".partial.json";

    private readonly string _directory;
    private readonly IFileAccess _files;
    private readonly Dictionary<(SessionId, string), Cached> _cache = [];

    private readonly object _gate = new();

    /// <summary>Creates the source.</summary>
    /// <param name="directory">The folder of the conversations.</param>
    /// <param name="files">Where they are read; the files of this computer by default.</param>
    public OllamaTranscriptSource(string directory, IFileAccess? files = null)
    {
        _directory = directory;
        _files = files ?? LocalFileAccess.Instance;
    }

    /// <inheritdoc />
    public Task<Conversation?> ReadAsync(SessionId session)
    {
        return Task.Run(() => Read(session));
    }

    /// <inheritdoc />
    public Task<Conversation?> ReadRecentAsync(SessionId session)
    {
        return ReadAsync(session);
    }

    /// <inheritdoc />
    /// <remarks>The only agent is the thread, what the model did for each message, kept in &lt;session&gt;.detail.jsonl.</remarks>
    public Task<Conversation?> ReadAgentAsync(SessionId session, string agentId)
    {
        return agentId == TabKindTraits.Ollama.ThreadAgentId ? Task.Run(() => Read(session, ".detail.jsonl", () => new ThreadReader(), withDraft: false)) : Task.FromResult<Conversation?>(null);
    }

    /// <inheritdoc />
    public Task<Conversation?> ReadAgentRecentAsync(SessionId session, string agentId)
    {
        return Task.FromResult<Conversation?>(null);
    }

    /// <inheritdoc />
    public Task<AgentMeta?> ReadAgentMetaAsync(SessionId session, string agentId)
    {
        return Task.FromResult<AgentMeta?>(null);
    }

    private Conversation? Read(SessionId session)
    {
        return Read(session, ".jsonl", () => new MessageReader(), withDraft: true);
    }

    // Whether a file that changed still starts as the one read: /resume puts another conversation in its place, which
    // may be longer, so its size alone does not tell. Read only when the file changed, once per message.
    private bool SameStart(string path, Cached cached)
    {
        if (cached.Offset == 0)
        {
            return true;
        }
        return _files.Read(path, 0, cached.Head.Length) is FileSlice head && head.Data.AsSpan().SequenceEqual(cached.Head);
    }

    private Conversation? Read(SessionId session, string extension, Func<ILineReader> create, bool withDraft)
    {
        string path = Path.Combine(_directory, session + extension);
        (SessionId, string) key = (session, extension);
        lock (_gate)
        {
            try
            {
                if (!_cache.TryGetValue(key, out Cached? cached))
                {
                    cached = new Cached(create());
                    _cache[key] = cached;
                }
                while (true)
                {
                    if (_files.Read(path, cached.Offset, ChunkBytes) is not FileSlice slice)
                    {
                        _cache.Remove(key);
                        return null;
                    }
                    if (slice.Size < cached.Offset || (slice.LastWrite != cached.LastWrite && !SameStart(path, cached)))
                    {
                        cached.Reset();
                        continue;
                    }
                    cached.Add(slice.Data);
                    cached.LastWrite = slice.LastWrite;
                    if (slice.ReachesEnd || slice.Data.Length == 0)
                    {
                        break;
                    }
                }
                return new Conversation(session, [.. cached.Entries, .. cached.Reader.Pending, .. (withDraft ? Draft(session) : [])], [], cached.LastWrite);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    // The reply being written, kept beside the conversation until it is done: a reply that does not end its turn yet.
    private ConversationEntry[] Draft(SessionId session)
    {
        if (_files.Read(Path.Combine(_directory, session + DraftExtension), 0, ChunkBytes) is not { ReachesEnd: true } slice)
        {
            return [];
        }
        try
        {
            using JsonDocument document = JsonDocument.Parse(slice.Data);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || StringOf(root, "text") is not { Length: > 0 } text)
            {
                return [];
            }
            DateTimeOffset? at = DateTimeOffset.TryParse(StringOf(root, "at"), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset parsed) ? parsed : null;
            return [new AssistantMessage(at, [new AssistantText(text)])];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Maps one line of a conversation to its entries; nothing for a line that is not a message.</summary>
    /// <param name="line">The line, without its end.</param>
    /// <returns>The entries: a prompt, a reply followed by the end of its turn, or the point of a compaction.</returns>
    public static IReadOnlyList<ConversationEntry> EntriesOf(ReadOnlySpan<byte> line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line.ToArray());
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || StringOf(root, "text") is not string text)
            {
                return [];
            }
            DateTimeOffset? at = DateTimeOffset.TryParse(StringOf(root, "at"), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset parsed) ? parsed : null;
            switch (StringOf(root, "role"))
            {
                case "user":
                    return [new UserPrompt(at, text)];
                case "assistant":
                    TimeSpan? duration = root.TryGetProperty("duration_ms", out JsonElement ms) && ms.TryGetInt64(out long milliseconds) ? TimeSpan.FromMilliseconds(milliseconds) : null;
                    bool interrupted = root.TryGetProperty("interrupted", out JsonElement flag) && flag.ValueKind == JsonValueKind.True;
                    return [new AssistantMessage(at - duration, [new AssistantText(text)], EndsTurn: true), new TurnEnd(at, duration, interrupted)];
                case "summary":
                    return [new CompactionMarker(at)];
                default:
                    return [];
            }
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? StringOf(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    // Maps the lines of a file to entries, in order; Pending holds what waits for a later line.
    private interface ILineReader
    {
        IReadOnlyList<ConversationEntry> Pending { get; }

        IReadOnlyList<ConversationEntry> Add(ReadOnlySpan<byte> line);

        void Reset();
    }

    // The conversation's lines, each read on its own.
    private sealed class MessageReader : ILineReader
    {
        public IReadOnlyList<ConversationEntry> Pending => [];

        public IReadOnlyList<ConversationEntry> Add(ReadOnlySpan<byte> line)
        {
            return EntriesOf(line);
        }

        public void Reset()
        {
        }
    }

    // The thread's lines: the question, the model's thinking and text with its figures, and the tool calls with their
    // arguments, their results and the exact request and response behind them. The calls of one model call wait for
    // the next one, whose context less theirs' caller's is exactly what they added: the model's own reply, the
    // results and what the chat template puts around them. They show meanwhile, without that figure.
    private sealed class ThreadReader : ILineReader
    {
        private readonly List<ToolCall> _calls = [];
        private DateTimeOffset? _callsAt;

        // The tokens Ollama read for the model call that asked for the waiting calls; null when unknown.
        private int? _context;

        public IReadOnlyList<ConversationEntry> Pending => _calls.Count > 0 ? [new AssistantMessage(_callsAt, [.. _calls])] : [];

        public IReadOnlyList<ConversationEntry> Add(ReadOnlySpan<byte> line)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(line.ToArray());
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return [];
                }
                DateTimeOffset? at = DateTimeOffset.TryParse(StringOf(root, "time"), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset parsed) ? parsed : null;
                switch (StringOf(root, "kind"))
                {
                    case "question":
                        string question = root.TryGetProperty("messages", out JsonElement messages) && messages.ValueKind == JsonValueKind.Array && messages.GetArrayLength() > 0
                            ? StringOf(messages[messages.GetArrayLength() - 1], "content") ?? "" : "";
                        List<ConversationEntry> asked = Flush(null);
                        _context = null;
                        asked.Add(new UserPrompt(at, question));
                        asked.Add(new Notice(at, $"{StringOf(root, "model")} · {(root.TryGetProperty("options", out JsonElement options) ? options.GetRawText() : "")}"));
                        return asked;
                    case "model":
                        bool hasFigures = root.TryGetProperty("figures", out JsonElement figures) && figures.ValueKind == JsonValueKind.Object;
                        int? read = hasFigures && figures.TryGetProperty("prompt_eval_count", out JsonElement count) && count.TryGetInt32(out int tokens) ? tokens : null;
                        List<ConversationEntry> entries = Flush(read - _context is int added and > 0 ? added : null);
                        _context = read;
                        List<AssistantBlock> blocks = [];
                        if (StringOf(root, "thinking") is { Length: > 0 } thinking)
                        {
                            blocks.Add(new AssistantThinking(thinking));
                        }
                        if (StringOf(root, "content") is { Length: > 0 } content)
                        {
                            blocks.Add(new AssistantText(content));
                        }
                        if (blocks.Count > 0)
                        {
                            entries.Add(new AssistantMessage(at, blocks));
                        }
                        if (hasFigures)
                        {
                            entries.Add(new Notice(at, figures.GetRawText()));
                        }
                        return entries;
                    case "tool":
                        // The size is the result's as the model read it, before the request and the response the
                        // thread shows under it.
                        string result = StringOf(root, "result") ?? "";
                        ResultSize size = ResultSize.Of(result);
                        if (root.TryGetProperty("http", out JsonElement http) && http.ValueKind == JsonValueKind.Object)
                        {
                            result += $"\n\n── Requête ──\n{StringOf(http, "request")}\n\n── Réponse ──\n{StringOf(http, "response") ?? "(aucune)"}";
                        }
                        string input = root.TryGetProperty("arguments", out JsonElement arguments) ? arguments.GetRawText() : "{}";
                        _callsAt ??= at;
                        _calls.Add(new ToolCall(at?.ToString("O", CultureInfo.InvariantCulture) ?? "", StringOf(root, "name") ?? "", input, new ToolResult(result, result.StartsWith("error:", StringComparison.Ordinal), Size: size)));
                        return [];
                    default:
                        return [];
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                return [];
            }
        }

        public void Reset()
        {
            _calls.Clear();
            _callsAt = null;
            _context = null;
        }

        // The waiting calls as one reply, with what they added when it is known, and none waiting after.
        private List<ConversationEntry> Flush(int? added)
        {
            List<ConversationEntry> entries = [];
            if (_calls.Count > 0)
            {
                entries.Add(new AssistantMessage(_callsAt, [.. _calls], AddedTokens: added));
            }
            _calls.Clear();
            _callsAt = null;
            return entries;
        }
    }

    // What was read of one conversation: the entries of its whole lines, and the start of a line still being written.
    private sealed class Cached(ILineReader reader)
    {
        public ILineReader Reader => reader;

        private readonly List<byte> _partial = [];

        public long Offset { get; private set; }

        public List<ConversationEntry> Entries { get; } = [];

        public DateTimeOffset? LastWrite { get; set; }

        /// <summary>The first bytes of the file, which tell it from another put in its place.</summary>
        public byte[] Head { get; private set; } = [];

        public void Reset()
        {
            Offset = 0;
            Head = [];
            _partial.Clear();
            Entries.Clear();
            reader.Reset();
        }

        public void Add(byte[] data)
        {
            if (Offset == 0)
            {
                Head = data[..Math.Min(data.Length, HeadBytes)];
            }
            Offset += data.Length;
            int start = 0;
            for (int index = Array.IndexOf(data, (byte)'\n'); index >= 0; index = Array.IndexOf(data, (byte)'\n', start))
            {
                _partial.AddRange(new ArraySegment<byte>(data, start, index - start));
                if (_partial.Count > 0)
                {
                    Entries.AddRange(reader.Add([.. _partial]));
                }
                _partial.Clear();
                start = index + 1;
            }
            _partial.AddRange(new ArraySegment<byte>(data, start, data.Length - start));
        }
    }
}
