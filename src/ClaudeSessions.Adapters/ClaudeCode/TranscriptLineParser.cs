using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using ClaudeSessions.Adapters.ClaudeCode.Dto;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Adapters.ClaudeCode;

/// <summary>
/// Knows the syntax of one transcript line: which JSON fields hold what. Every line with a uuid
/// is kept, whatever its type, because the chain of parentUuid runs through all of them
/// (attachment lines sit between a prompt and its reply). Lines without a uuid (titles, modes,
/// request logs, file history...) are dropped here, so a new kind of line changes nothing.
/// </summary>
internal static class TranscriptLineParser
{
    /// <summary>Longest text kept from a prompt, a block or a tool result; the rest is cut.</summary>
    public const int MaxTextLength = 20_000;

    /// <summary>Most lines kept from the file change of one tool result; the rest is left out.</summary>
    public const int MaxPatchLines = 2_000;

    /// <summary>A prompt, a command or a tool result. The other line types that carry the conversation follow.</summary>
    public const string User = "user";

    /// <summary>A model reply, one line per content block.</summary>
    public const string Assistant = "assistant";

    /// <summary>A message from Claude Code itself: command output, compaction, notices.</summary>
    public const string System = "system";

    /// <summary>The attachment type of a message typed while Claude worked, which Claude Code hands it mid-turn.</summary>
    public const string QueuedCommand = "queued_command";

    /// <summary>The command mode of a queued_command attachment that hands Claude a background task's end mid-turn.</summary>
    public const string TaskNotificationMode = "task-notification";

    private const string Ellipsis = "…";

    /// <summary>Reads one line of a transcript.</summary>
    /// <param name="line">The line's UTF-8 bytes, without its line break.</param>
    /// <returns>The message it holds, or null when it is not a message or not valid JSON.</returns>
    public static TranscriptRecord? Parse(ReadOnlyMemory<byte> line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            return Read(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the line Claude Code ends a transcript with when it carries the session on in a new one, as an
    /// automatic compaction does: <c>{"type":"continued-in","continuedInSessionId":...}</c>.
    /// </summary>
    /// <param name="line">The line's UTF-8 bytes, without its line break.</param>
    /// <returns>The session it continues in, or null for any other line.</returns>
    public static string? ContinuedIn(ReadOnlyMemory<byte> line)
    {
        if (line.Span.IndexOf("\"continued-in\""u8) < 0)
        {
            return null;
        }
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && Text(root, "type") == "continued-in" ? OptionalText(root, "continuedInSessionId") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads a line Claude Code writes when its queue of messages typed while it was busy changes.</summary>
    /// <param name="line">The line's UTF-8 bytes, without its line break.</param>
    /// <returns>The change, or null for any other line.</returns>
    public static QueueOperation? Queue(ReadOnlyMemory<byte> line)
    {
        if (line.Span.IndexOf("\"queue-operation\""u8) < 0)
        {
            return null;
        }
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && Text(root, "type") == "queue-operation" && OptionalText(root, "operation") is string operation
                ? new QueueOperation(operation, Timestamp(root), OptionalText(root, "content"))
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TranscriptRecord? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        string kind = Text(root, "type");
        string uuid = Text(root, "uuid");
        if (uuid.Length == 0)
        {
            return null;
        }
        if (root.TryGetProperty("attachment", out JsonElement attachment) && attachment.ValueKind == JsonValueKind.Object)
        {
            return Attachment(root, kind, uuid, attachment);
        }
        JsonElement content = default;
        string? messageId = null;
        string stopReason = "";
        int outputTokens = 0;
        int contextTokens = 0;
        if (root.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.Object)
        {
            message.TryGetProperty("content", out content);
            messageId = OptionalText(message, "id");
            stopReason = Text(message, "stop_reason");
            if (message.TryGetProperty("usage", out JsonElement usage) && usage.ValueKind == JsonValueKind.Object)
            {
                outputTokens = Number(usage, "output_tokens");
                // The context the model read: what was sent fresh, what went into the cache and what came from it.
                contextTokens = Number(usage, "input_tokens") + Number(usage, "cache_creation_input_tokens") + Number(usage, "cache_read_input_tokens");
            }
        }
        else
        {
            root.TryGetProperty("content", out content);
        }
        return new TranscriptRecord(
            kind,
            uuid,
            OptionalText(root, "parentUuid"),
            OptionalText(root, "logicalParentUuid"),
            Flag(root, "isSidechain"),
            Flag(root, "isMeta"),
            Flag(root, "isCompactSummary"),
            Text(root, "subtype"),
            messageId,
            Timestamp(root),
            content.ValueKind == JsonValueKind.String ? CappedString(content) : null,
            content.ValueKind == JsonValueKind.Array ? Blocks(content) : [],
            Patch: Patch(root),
            StopReason: stopReason,
            OutputTokens: outputTokens,
            DurationMs: root.TryGetProperty("durationMs", out JsonElement duration) && duration.ValueKind == JsonValueKind.Number && duration.TryGetInt64(out long milliseconds) ? milliseconds : null,
            AgentId: AgentIdOf(root),
            AgentInBackground: AgentInBackground(root),
            ContextTokens: contextTokens);
    }

    // toolUseResult of a call that started a subagent: an Agent call, or a skill forked into an agent.
    private static string? AgentIdOf(JsonElement root)
    {
        return root.TryGetProperty("toolUseResult", out JsonElement result) && result.ValueKind == JsonValueKind.Object
            && OptionalText(result, "agentId") is string id && AgentIds.IsAgentId(id) ? id : null;
    }

    // A background agent's launch says isAsync; a skill forked into an agent says background.
    private static bool AgentInBackground(JsonElement root)
    {
        return root.TryGetProperty("toolUseResult", out JsonElement result) && result.ValueKind == JsonValueKind.Object
            && (IsTrue(result, "isAsync") || IsTrue(result, "background"));
    }

    private static bool IsTrue(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
    }

    // toolUseResult of an Edit or a Write: structuredPatch holds the hunks of a change; a Write that
    // creates a file has none and gives its content, shown as one hunk of added lines.
    private static List<DiffHunk>? Patch(JsonElement root)
    {
        if (!root.TryGetProperty("toolUseResult", out JsonElement result) || result.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        int budget = MaxPatchLines;
        List<DiffHunk> hunks = [];
        if (result.TryGetProperty("structuredPatch", out JsonElement patch) && patch.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement hunk in patch.EnumerateArray())
            {
                if (hunk.ValueKind != JsonValueKind.Object || !hunk.TryGetProperty("lines", out JsonElement lines) || lines.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                List<string> kept = [];
                foreach (JsonElement line in lines.EnumerateArray())
                {
                    if (budget-- <= 0)
                    {
                        break;
                    }
                    kept.Add(line.ValueKind == JsonValueKind.String ? line.GetString() ?? "" : "");
                }
                hunks.Add(new DiffHunk(Number(hunk, "oldStart"), Number(hunk, "newStart"), kept));
            }
        }
        if (hunks.Count == 0 && Text(result, "type") == "create" && result.TryGetProperty("content", out JsonElement created) && created.ValueKind == JsonValueKind.String)
        {
            string[] lines = (created.GetString() ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
            hunks.Add(new DiffHunk(0, 1, [.. lines.Take(budget).Select(line => "+" + line)]));
        }
        return hunks.Count == 0 ? null : hunks;
    }

    private static int Number(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : 0;
    }

    // An attachment line links the chain; a skill_listing one also lists the skills, names apart and
    // "- name: description" lines in its content; a queued_command one holds a message typed while Claude worked,
    // or, flagged isMeta in the attachment, a message of another agent handed to Claude mid-turn, or, in the
    // task-notification mode, the notice of a background task's end handed to Claude mid-turn.
    private static TranscriptRecord Attachment(JsonElement root, string kind, string uuid, JsonElement attachment)
    {
        string type = Text(attachment, "type");
        string? content = type switch
        {
            "skill_listing" => Text(attachment, "content"),
            QueuedCommand when Text(attachment, "commandMode") is "prompt" or "" or TaskNotificationMode && attachment.TryGetProperty("prompt", out JsonElement prompt) && prompt.ValueKind == JsonValueKind.String
                => CappedString(prompt),
            _ => null,
        };
        List<string> names = [];
        if (type == "skill_listing" && attachment.TryGetProperty("names", out JsonElement listed) && listed.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement name in listed.EnumerateArray())
            {
                if (name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } text)
                {
                    names.Add(text);
                }
            }
        }
        return new TranscriptRecord(
            kind,
            uuid,
            OptionalText(root, "parentUuid"),
            OptionalText(root, "logicalParentUuid"),
            Flag(root, "isSidechain"),
            Flag(root, "isMeta") || Flag(attachment, "isMeta"),
            false,
            "",
            null,
            Timestamp(root),
            content,
            [],
            type,
            names,
            Flag(attachment, "isInitial"));
    }

    private static List<TranscriptBlock> Blocks(JsonElement content)
    {
        List<TranscriptBlock> blocks = [];
        foreach (JsonElement block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            string type = Text(block, "type");
            blocks.Add(type switch
            {
                "text" => new TranscriptBlock(type, CappedText(block, "text"), "", "", "", false),
                "thinking" => new TranscriptBlock(type, CappedText(block, "thinking"), "", "", "", false),
                "image" => new TranscriptBlock(type, "[image]", "", "", "", false),
                "tool_use" => new TranscriptBlock(type, "", Text(block, "id"), Text(block, "name"), CappedRaw(block, "input"), false, InputLength: RawLength(block, "input")),
                "tool_result" => new TranscriptBlock(type, ResultText(block), Text(block, "tool_use_id"), "", "", Flag(block, "is_error"), ResultSizeOf(block)),
                _ => new TranscriptBlock(type, "", "", "", "", false),
            });
        }
        return blocks;
    }

    // The size of a whole tool result, read from the escaped bytes of its strings without making them whole, as
    // CappedString does.
    private static ResultSize ResultSizeOf(JsonElement block)
    {
        if (!block.TryGetProperty("content", out JsonElement content))
        {
            return ResultSize.None;
        }
        if (content.ValueKind == JsonValueKind.String)
        {
            return SizeOf(content);
        }
        ResultSize total = ResultSize.None;
        if (content.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement part in content.EnumerateArray())
            {
                if (part.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                switch (Text(part, "type"))
                {
                    case "text" when part.TryGetProperty("text", out JsonElement text) && text.ValueKind == JsonValueKind.String:
                        total = total.Plus(SizeOf(text));
                        break;
                    case "image":
                        total = total.Plus(new ResultSize(0, 0, 1));
                        break;
                }
            }
        }
        return total;
    }

    // Lines and characters of a JSON string, counted on its escaped UTF-8 bytes between the quotes, as
    // ResultSize.Of counts a whole text: an escape sequence or a character is one UTF-16 character (two past the
    // basic plane), and the line breaks that end the text are left out.
    private static ResultSize SizeOf(JsonElement value)
    {
        ReadOnlySpan<byte> raw = JsonMarshal.GetRawUtf8Value(value);
        int last = raw.Length - 1;
        int characters = 0;
        int breaks = 0;
        int trailingBreaks = 0;
        int index = 1;
        while (index < last)
        {
            byte current = raw[index];
            if (current == '\\' && index + 1 < last)
            {
                bool isBreak = raw[index + 1] == 'n';
                breaks += isBreak ? 1 : 0;
                trailingBreaks = isBreak ? trailingBreaks + 1 : 0;
                index += raw[index + 1] == 'u' ? 6 : 2;
            }
            else
            {
                trailingBreaks = 0;
                index += current < 0xC0 ? 1 : current < 0xE0 ? 2 : current < 0xF0 ? 3 : 4;
                // Past the basic plane, a character takes two in UTF-16, as in a string.
                characters += current >= 0xF0 ? 1 : 0;
            }
            characters++;
        }
        int kept = characters - trailingBreaks;
        return kept == 0 ? ResultSize.None : new ResultSize(breaks - trailingBreaks + 1, kept + 1, 0);
    }

    // A tool result holds a string, or a list of text and image parts.
    private static string ResultText(JsonElement block)
    {
        if (!block.TryGetProperty("content", out JsonElement content))
        {
            return "";
        }
        if (content.ValueKind == JsonValueKind.String)
        {
            return CappedString(content);
        }
        if (content.ValueKind != JsonValueKind.Array)
        {
            return "";
        }
        StringBuilder text = new();
        foreach (JsonElement part in content.EnumerateArray())
        {
            // Once the cap is reached, the parts after it are not read at all.
            if (text.Length > MaxTextLength)
            {
                break;
            }
            string piece = part.ValueKind != JsonValueKind.Object ? "" : Text(part, "type") switch
            {
                "text" => CappedText(part, "text"),
                "image" => "[image]",
                _ => "",
            };
            if (piece.Length > 0)
            {
                text.Append(text.Length > 0 ? "\n" : "").Append(piece);
            }
        }
        return Cap(text.ToString());
    }

    private static string CappedText(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? CappedString(value) : "";
    }

    // The value of a JSON string, cut as Cap does, without first making the whole string: a tool output or a file
    // read can be megabytes long, and making it whole only to cut it fed the garbage collector. Its escaped UTF-8
    // bytes are decoded only as far as the cap.
    private static string CappedString(JsonElement value)
    {
        ReadOnlySpan<byte> raw = JsonMarshal.GetRawUtf8Value(value);
        // A character takes at least one byte: within the cap in bytes, it is within the cap in characters.
        if (raw.Length <= MaxTextLength + 2)
        {
            return value.GetString() ?? "";
        }
        int last = raw.Length - 1;
        char[] buffer = ArrayPool<char>.Shared.Rent(MaxTextLength + 2);
        try
        {
            int count = 0;
            int index = 1;
            while (index < last && count < MaxTextLength)
            {
                byte current = raw[index];
                if (current == '\\' && index + 1 < last)
                {
                    byte escaped = raw[index + 1];
                    if (escaped == 'u' && index + 5 < last
                        && ushort.TryParse(Encoding.ASCII.GetString(raw.Slice(index + 2, 4)), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code))
                    {
                        buffer[count++] = (char)code;
                        index += 6;
                        continue;
                    }
                    buffer[count++] = escaped switch
                    {
                        (byte)'n' => '\n',
                        (byte)'t' => '\t',
                        (byte)'r' => '\r',
                        (byte)'b' => '\b',
                        (byte)'f' => '\f',
                        _ => (char)escaped,
                    };
                    index += 2;
                }
                else if (current < 0x80)
                {
                    buffer[count++] = (char)current;
                    index++;
                }
                else
                {
                    Rune.DecodeFromUtf8(raw[index..last], out Rune rune, out int used);
                    count += rune.EncodeToUtf16(buffer.AsSpan(count));
                    index += Math.Max(used, 1);
                }
            }
            string text = new(buffer, 0, Math.Min(count, MaxTextLength));
            return index < last ? text + Ellipsis : text;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    // The length of a value's raw JSON, in UTF-8 bytes, whole: 0 when it is missing.
    private static int RawLength(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) ? JsonMarshal.GetRawUtf8Value(value).Length : 0;
    }

    // The raw JSON of a value, such as a tool's input, cut at the cap without making it whole first.
    private static string CappedRaw(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return "";
        }
        ReadOnlySpan<byte> raw = JsonMarshal.GetRawUtf8Value(value);
        if (raw.Length <= MaxTextLength)
        {
            return value.GetRawText();
        }
        // Back to the start of a character, never inside one.
        int cut = MaxTextLength;
        while (cut > 0 && (raw[cut] & 0xC0) == 0x80)
        {
            cut--;
        }
        return Encoding.UTF8.GetString(raw[..cut]) + Ellipsis;
    }

    private static string Text(JsonElement element, string name)
    {
        return OptionalText(element, name) ?? "";
    }

    private static string? OptionalText(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static bool Flag(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
    }

    private static DateTimeOffset? Timestamp(JsonElement root)
    {
        return DateTimeOffset.TryParse(OptionalText(root, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value)
            ? value
            : null;
    }

    private static string Cap(string text)
    {
        return text.Length <= MaxTextLength ? text : string.Concat(text.AsSpan(0, MaxTextLength), Ellipsis);
    }
}
