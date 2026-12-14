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

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// Reads the conversations ollama-connector (ollama-local repo) keeps under ~/ministral/.conversations/&lt;session&gt;.jsonl, one JSON
/// line per message: {"role":"user","text","at"} for the owner's, and for the model's the same with "duration_ms" and
/// "interrupted". Each file is read incrementally and kept in memory; one that shrank, set aside by /clear, is read
/// again from its start. While the model answers, the text written so far is in &lt;session&gt;.partial.json
/// ({"text","at"}), shown as a reply that does not end its turn yet. A tab chatting with the local model has no subagent.
/// </summary>
public sealed class MinistralTranscriptSource : ITranscriptSource
{
    // Most bytes read at once, under the bridge's limit.
    private const int ChunkBytes = 1024 * 1024;

    // Beside the conversation, the reply being written.
    private const string DraftExtension = ".partial.json";

    private readonly string _directory;
    private readonly IFileAccess _files;
    private readonly Dictionary<(SessionId, string), Cached> _cache = [];

    private delegate IReadOnlyList<ConversationEntry> LineParser(ReadOnlySpan<byte> line);
    private readonly object _gate = new();

    /// <summary>Creates the source.</summary>
    /// <param name="directory">The folder of the conversations.</param>
    /// <param name="files">Where they are read; the files of this computer by default.</param>
    public MinistralTranscriptSource(string directory, IFileAccess? files = null)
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

    /// <summary>The agent id of the thread: what the model did for each message, kept in &lt;session&gt;.detail.jsonl.</summary>
    public const string ThreadId = "fil";

    /// <inheritdoc />
    public Task<Conversation?> ReadAgentAsync(SessionId session, string agentId)
    {
        return agentId == ThreadId ? Task.Run(() => Read(session, ".detail.jsonl", ThreadEntriesOf, withDraft: false)) : Task.FromResult<Conversation?>(null);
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
        return Read(session, ".jsonl", EntriesOf, withDraft: true);
    }

    private Conversation? Read(SessionId session, string extension, LineParser parse, bool withDraft)
    {
        string path = Path.Combine(_directory, session + extension);
        (SessionId, string) key = (session, extension);
        lock (_gate)
        {
            try
            {
                if (!_cache.TryGetValue(key, out Cached? cached))
                {
                    cached = new Cached(parse);
                    _cache[key] = cached;
                }
                while (true)
                {
                    if (_files.Read(path, cached.Offset, ChunkBytes) is not FileSlice slice)
                    {
                        _cache.Remove(key);
                        return null;
                    }
                    if (slice.Size < cached.Offset)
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
                return new Conversation(session, [.. cached.Entries, .. (withDraft ? Draft(session) : [])], [], cached.LastWrite);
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
    /// <returns>The entries: a prompt, or a reply followed by the end of its turn.</returns>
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
                default:
                    return [];
            }
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Maps one line of the thread to its entries: the question, the model's thinking and text with its
    /// figures, or a tool call with its arguments, its result and the exact request and response behind it.</summary>
    /// <param name="line">The line, without its end.</param>
    /// <returns>The entries; nothing for a line that is not a record.</returns>
    public static IReadOnlyList<ConversationEntry> ThreadEntriesOf(ReadOnlySpan<byte> line)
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
                    return [new UserPrompt(at, question), new Notice(at, $"{StringOf(root, "model")} · {(root.TryGetProperty("options", out JsonElement options) ? options.GetRawText() : "")}")];
                case "model":
                    List<AssistantBlock> blocks = [];
                    if (StringOf(root, "thinking") is { Length: > 0 } thinking)
                    {
                        blocks.Add(new AssistantThinking(thinking));
                    }
                    if (StringOf(root, "content") is { Length: > 0 } content)
                    {
                        blocks.Add(new AssistantText(content));
                    }
                    List<ConversationEntry> entries = blocks.Count > 0 ? [new AssistantMessage(at, blocks)] : [];
                    if (root.TryGetProperty("figures", out JsonElement figures) && figures.ValueKind == JsonValueKind.Object)
                    {
                        entries.Add(new Notice(at, figures.GetRawText()));
                    }
                    return entries;
                case "tool":
                    string result = StringOf(root, "result") ?? "";
                    if (root.TryGetProperty("http", out JsonElement http) && http.ValueKind == JsonValueKind.Object)
                    {
                        result += $"\n\n── Requête ──\n{StringOf(http, "request")}\n\n── Réponse ──\n{StringOf(http, "response") ?? "(aucune)"}";
                    }
                    string input = root.TryGetProperty("arguments", out JsonElement arguments) ? arguments.GetRawText() : "{}";
                    ToolCall call = new(at?.ToString("O", CultureInfo.InvariantCulture) ?? "", StringOf(root, "name") ?? "", input, new ToolResult(result, result.StartsWith("error:", StringComparison.Ordinal)));
                    return [new AssistantMessage(at, [call])];
                default:
                    return [];
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    private static string? StringOf(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    // What was read of one conversation: the entries of its whole lines, and the start of a line still being written.
    private sealed class Cached(LineParser parse)
    {
        private readonly List<byte> _partial = [];

        public long Offset { get; private set; }

        public List<ConversationEntry> Entries { get; } = [];

        public DateTimeOffset? LastWrite { get; set; }

        public void Reset()
        {
            Offset = 0;
            _partial.Clear();
            Entries.Clear();
        }

        public void Add(byte[] data)
        {
            Offset += data.Length;
            int start = 0;
            for (int index = Array.IndexOf(data, (byte)'\n'); index >= 0; index = Array.IndexOf(data, (byte)'\n', start))
            {
                _partial.AddRange(new ArraySegment<byte>(data, start, index - start));
                if (_partial.Count > 0)
                {
                    Entries.AddRange(parse([.. _partial]));
                }
                _partial.Clear();
                start = index + 1;
            }
            _partial.AddRange(new ArraySegment<byte>(data, start, data.Length - start));
        }
    }
}
