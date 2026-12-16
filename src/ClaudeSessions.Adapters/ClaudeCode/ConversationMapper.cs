using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeSessions.Adapters.ClaudeCode.Dto;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Adapters.ClaudeCode;

/// <summary>
/// Knows what transcript messages mean. A model reply spans one line per block, all sharing
/// the reply's message id. A tool result is a user line answering a call by its id, and with
/// parallel calls each result hangs off its own call, outside the active chain, so results are
/// matched by id. Commands come as user lines wrapped in tags (command-name, bash-input,
/// local-command-stdout...).
/// </summary>
internal static partial class ConversationMapper
{
    private const string InterruptionMark = "[Request interrupted by user";
    private const string ReportFollows = "The report follows:";

    /// <summary>Turns the active branch into conversation entries.</summary>
    /// <param name="branch">The active branch, oldest first.</param>
    /// <param name="all">Every message line, in file order, to find reply blocks and tool results off the chain.</param>
    /// <param name="includeSidechain">True to read a subagent's own transcript, whose lines are all sidechain ones; a
    /// session's transcript leaves them out.</param>
    /// <returns>The entries, oldest first.</returns>
    public static IReadOnlyList<ConversationEntry> Map(IReadOnlyList<TranscriptRecord> branch, IReadOnlyList<TranscriptRecord> all, bool includeSidechain = false)
    {
        Dictionary<string, TranscriptRecord> results = ToolResults(all, includeSidechain);
        Dictionary<string, List<TranscriptRecord>> replies = ReplyLines(branch, all, includeSidechain);
        HashSet<string> shown = new(StringComparer.Ordinal);
        List<ConversationEntry> entries = [];
        // The last reply, by its place in the entries, and the context it read: the next reply's context, less this
        // one, is exactly what the last reply added, as long as nothing else came in between.
        int? lastReply = null;
        int lastContext = 0;
        foreach (TranscriptRecord record in branch)
        {
            bool opensReply = record.Kind == TranscriptLineParser.Assistant && (record.MessageId is null || !shown.Contains(record.MessageId));
            ConversationEntry? entry = record.Kind switch
            {
                TranscriptLineParser.Assistant => Reply(record, replies, results, shown),
                TranscriptLineParser.User => FromUser(record),
                TranscriptLineParser.System => FromSystem(record),
                // A message typed while Claude works is recorded as a queued_command attachment, not a user line; a
                // subagent's report handed over mid-turn is one too, flagged isMeta like the user line it is otherwise,
                // and so is a background task's end notice handed over mid-turn, kept as the notice it is otherwise.
                _ when record.AttachmentType == TranscriptLineParser.QueuedCommand && (includeSidechain || !record.IsSidechain) && !record.IsMeta && record.Text is { Length: > 0 } queued => Classify(record.Timestamp, queued),
                _ => null,
            };
            if (opensReply)
            {
                int context = ContextOf(record, replies);
                if (lastReply is int index && lastContext > 0 && context > lastContext && entries[index] is AssistantMessage last)
                {
                    entries[index] = last with { AddedTokens = context - lastContext };
                }
                lastReply = entry is AssistantMessage ? entries.Count : null;
                lastContext = context;
            }
            else if (entry is not null)
            {
                // A prompt, a command, a compaction: the context grew by more than the last reply.
                lastReply = null;
                lastContext = 0;
            }
            if (entry is not null)
            {
                entries.Add(entry);
            }
        }
        return entries;
    }

    // The context a reply read, the same on each of its lines; 0 when the transcript does not tell.
    private static int ContextOf(TranscriptRecord record, Dictionary<string, List<TranscriptRecord>> replies)
    {
        return record.MessageId is not null && replies.TryGetValue(record.MessageId, out List<TranscriptRecord>? lines)
            ? lines.Max(line => line.ContextTokens)
            : record.ContextTokens;
    }

    /// <summary>
    /// Gathers the skills Claude Code listed to the model: a full listing at the first prompt, then the new
    /// ones as they appear. Each skill_listing attachment names its skills and gives "- name: description"
    /// lines, a description possibly running over several lines.
    /// </summary>
    /// <param name="all">Every line, in file order.</param>
    /// <returns>The skills, by name.</returns>
    public static IReadOnlyList<SkillInfo> Skills(IReadOnlyList<TranscriptRecord> all)
    {
        SortedDictionary<string, SkillInfo> skills = new(StringComparer.OrdinalIgnoreCase);
        foreach (TranscriptRecord record in all.Where(r => r.AttachmentType == "skill_listing" && !r.IsSidechain))
        {
            if (record.IsInitialListing)
            {
                skills.Clear();
            }
            IReadOnlyList<string> names = record.SkillNames ?? [];
            string content = record.Text ?? "";
            foreach (string name in names)
            {
                skills[name] = new SkillInfo(name, DescriptionOf(content, name, names));
            }
        }
        return [.. skills.Values];
    }

    // The text after "- name: ", up to the next listed skill's line.
    private static string DescriptionOf(string content, string name, IReadOnlyList<string> names)
    {
        string marker = "- " + name + ":";
        int start = content.StartsWith(marker, StringComparison.Ordinal) ? 0 : content.IndexOf("\n" + marker, StringComparison.Ordinal) + 1;
        if (start < 0 || (start == 0 && !content.StartsWith(marker, StringComparison.Ordinal)))
        {
            return "";
        }
        start += marker.Length;
        int end = content.Length;
        foreach (string other in names)
        {
            int next = content.IndexOf("\n- " + other + ":", start, StringComparison.Ordinal);
            if (next >= 0 && next < end)
            {
                end = next;
            }
        }
        return content[start..end].Trim();
    }

    // The line that answers each call, by the call's id: its result block, and what Claude Code recorded with it.
    private static Dictionary<string, TranscriptRecord> ToolResults(IReadOnlyList<TranscriptRecord> all, bool includeSidechain)
    {
        Dictionary<string, TranscriptRecord> results = new(StringComparer.Ordinal);
        foreach (TranscriptRecord record in all.Where(r => r.Kind == TranscriptLineParser.User && (includeSidechain || !r.IsSidechain)))
        {
            foreach (TranscriptBlock block in record.Blocks.Where(b => b.Type == "tool_result" && b.ToolUseId.Length > 0))
            {
                results[block.ToolUseId] = record;
            }
        }
        return results;
    }

    // A call with its result once it came, and, for a call that started or messaged a subagent, the agent's id.
    private static ToolCall CallOf(TranscriptBlock block, Dictionary<string, TranscriptRecord> results)
    {
        if (!results.TryGetValue(block.ToolUseId, out TranscriptRecord? answer))
        {
            return new ToolCall(block.ToolUseId, block.Name, block.Input, null, MessagedAgentId: MessagedAgentOf(block), InputLength: block.InputLength);
        }
        TranscriptBlock result = answer.Blocks.First(b => b.Type == "tool_result" && b.ToolUseId == block.ToolUseId);
        return new ToolCall(block.ToolUseId, block.Name, block.Input, new ToolResult(Plain(result.Text), result.IsError, answer.Patch, result.Size),
            answer.AgentId, answer.AgentInBackground, MessagedAgentOf(block), block.InputLength);
    }

    // SendMessage names its addressee in "to": an agent by its id, or a session by its name, which is not an agent's.
    private static string? MessagedAgentOf(TranscriptBlock block)
    {
        if (block.Name != "SendMessage" || block.Input.Length == 0)
        {
            return null;
        }
        try
        {
            using JsonDocument input = JsonDocument.Parse(block.Input);
            return input.RootElement.ValueKind == JsonValueKind.Object && input.RootElement.TryGetProperty("to", out JsonElement to)
                && to.ValueKind == JsonValueKind.String && AgentIds.IsAgentId(to.GetString()) ? to.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Every line of each reply the branch passes through, even lines the chain skips.
    private static Dictionary<string, List<TranscriptRecord>> ReplyLines(IReadOnlyList<TranscriptRecord> branch, IReadOnlyList<TranscriptRecord> all, bool includeSidechain)
    {
        HashSet<string> ids = new(
            branch.Where(r => r.Kind == TranscriptLineParser.Assistant && r.MessageId is not null).Select(r => r.MessageId!),
            StringComparer.Ordinal);
        Dictionary<string, List<TranscriptRecord>> lines = new(StringComparer.Ordinal);
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (TranscriptRecord record in all)
        {
            if (record.Kind != TranscriptLineParser.Assistant || (record.IsSidechain && !includeSidechain) || record.MessageId is null
                || !ids.Contains(record.MessageId) || !seen.Add(record.Uuid))
            {
                continue;
            }
            if (!lines.TryGetValue(record.MessageId, out List<TranscriptRecord>? reply))
            {
                reply = [];
                lines[record.MessageId] = reply;
            }
            reply.Add(record);
        }
        return lines;
    }

    private static AssistantMessage? Reply(
        TranscriptRecord record,
        Dictionary<string, List<TranscriptRecord>> replies,
        Dictionary<string, TranscriptRecord> results,
        HashSet<string> shown)
    {
        IReadOnlyList<TranscriptRecord> lines = [record];
        if (record.MessageId is not null)
        {
            if (!shown.Add(record.MessageId))
            {
                return null;
            }
            lines = replies.TryGetValue(record.MessageId, out List<TranscriptRecord>? reply) ? reply : lines;
        }
        List<AssistantBlock> blocks = [];
        foreach (TranscriptBlock block in lines.SelectMany(line => line.Blocks))
        {
            AssistantBlock? converted = block.Type switch
            {
                "text" when block.Text.Trim().Length > 0 => new AssistantText(block.Text),
                "thinking" when block.Text.Trim().Length > 0 => new AssistantThinking(block.Text),
                "tool_use" => CallOf(block, results),
                _ => null,
            };
            if (converted is not null)
            {
                blocks.Add(converted);
            }
        }
        // Every line of a reply repeats its usage as it stood when the line was written: the largest is the latest.
        int outputTokens = lines.Max(line => line.OutputTokens);
        bool endsTurn = lines.Any(line => line.StopReason == "end_turn");
        return blocks.Count > 0 ? new AssistantMessage(record.Timestamp, blocks, outputTokens, endsTurn) : null;
    }

    private static ConversationEntry? FromUser(TranscriptRecord record)
    {
        if (record.IsMeta || record.IsCompactSummary)
        {
            return null;
        }
        if (record.Text is not null)
        {
            return Classify(record.Timestamp, record.Text);
        }
        string[] parts = [.. record.Blocks.Where(b => b.Type is "text" or "image").Select(b => b.Text).Where(t => t.Length > 0)];
        return parts.Length > 0 ? Classify(record.Timestamp, string.Join("\n", parts)) : null;
    }

    private static ConversationEntry? FromSystem(TranscriptRecord record)
    {
        string text = record.Text ?? "";
        return record.Subtype switch
        {
            "compact_boundary" => new CompactionMarker(record.Timestamp),
            "turn_duration" => new TurnEnd(record.Timestamp, record.DurationMs is long milliseconds ? TimeSpan.FromMilliseconds(milliseconds) : null, false),
            "local_command" => new CommandOutput(record.Timestamp, Plain(Tags(text).GetValueOrDefault("local-command-stdout", StripTags(text)))),
            "informational" when text.Trim().Length > 0 => new Notice(record.Timestamp, text),
            _ => null,
        };
    }

    // A user message is a typed prompt, or a command wrapped in tags.
    private static ConversationEntry? Classify(DateTimeOffset? timestamp, string text)
    {
        // Claude Code records the Escape that stops a turn as a user line, "[Request interrupted by user]" or
        // "[Request interrupted by user for tool use]".
        if (text.StartsWith(InterruptionMark, StringComparison.Ordinal))
        {
            return new TurnEnd(timestamp, null, true);
        }
        if (AgentFrame().Match(text) is { Success: true } frame)
        {
            return AgentMessageOf(timestamp, frame);
        }
        Match leading = LeadingTag().Match(text);
        if (!leading.Success)
        {
            return new UserPrompt(timestamp, text);
        }
        Dictionary<string, string> tags = Tags(text);
        return leading.Groups["tag"].Value switch
        {
            "command-name" or "command-message" => new SlashCommand(
                timestamp,
                tags.GetValueOrDefault("command-name", "/" + tags.GetValueOrDefault("command-message", "")),
                tags.GetValueOrDefault("command-args", "")),
            "bash-input" => new ShellCommand(timestamp, tags.GetValueOrDefault("bash-input", "")),
            "bash-stdout" or "bash-stderr" => new CommandOutput(
                timestamp,
                Plain(string.Join("\n", new[] { tags.GetValueOrDefault("bash-stdout", ""), tags.GetValueOrDefault("bash-stderr", "") }.Where(s => s.Length > 0)))),
            "local-command-stdout" => new CommandOutput(timestamp, Plain(tags.GetValueOrDefault("local-command-stdout", ""))),
            "local-command-caveat" or "system-reminder" => null,
            "task-notification" => TaskNotice(timestamp, text),
            _ => new Notice(timestamp, StripTags(text)),
        };
    }

    // The end of background tasks: the subagents it names, by id, and what became of them. A shell's or a workflow's
    // end names none and stays a plain notice.
    private static Notice TaskNotice(DateTimeOffset? timestamp, string text)
    {
        List<string> agents = [.. TaskId().Matches(text).Select(match => match.Groups["id"].Value).Where(AgentIds.IsAgentId).Distinct(StringComparer.Ordinal)];
        return agents.Count == 0
            ? new Notice(timestamp, StripTags(text))
            : new Notice(timestamp, StripTags(text), agents, TaskStatus().Match(text) is { Success: true } status ? status.Groups["status"].Value : null);
    }

    // A subagent's report starts with a frame warning that it is model output, up to "The report follows:", then
    // the report with each line indented by the harness. A message of another session names it in from-name.
    private static AgentMessage AgentMessageOf(DateTimeOffset? timestamp, Match frame)
    {
        string body = frame.Groups["body"].Value;
        if (frame.Groups["tag"].Value == "agent-message")
        {
            int follows = body.IndexOf(ReportFollows, StringComparison.Ordinal);
            if (follows >= 0)
            {
                body = body[(follows + ReportFollows.Length)..];
            }
            body = ReportIndent().Replace(body, "");
            Match from = SenderId().Match(frame.Groups["attributes"].Value);
            return new AgentMessage(timestamp, "", body.Trim(), from.Success && AgentIds.IsAgentId(from.Groups["id"].Value) ? from.Groups["id"].Value : null);
        }
        Match name = SenderName().Match(frame.Groups["attributes"].Value);
        return new AgentMessage(timestamp, name.Success ? name.Groups["name"].Value : "", body.Trim());
    }

    private static Dictionary<string, string> Tags(string text)
    {
        Dictionary<string, string> tags = new(StringComparer.Ordinal);
        foreach (Match match in TaggedSection().Matches(text))
        {
            tags.TryAdd(match.Groups["tag"].Value, match.Groups["body"].Value.Trim());
        }
        return tags;
    }

    private static string StripTags(string text)
    {
        return AnyTag().Replace(text, "").Trim();
    }

    // Command output keeps the terminal's color and style codes; a view shows plain text.
    private static string Plain(string text)
    {
        return TerminalText.Plain(text);
    }

    [GeneratedRegex(@"^\s*<(?<tag>[a-z][a-z-]*)>")]
    private static partial Regex LeadingTag();

    [GeneratedRegex(@"^\s*<(?<tag>agent-message|cross-session-message)(?<attributes>\s[^>]*)?>(?<body>.*?)(?:</\k<tag>>|\z)", RegexOptions.Singleline)]
    private static partial Regex AgentFrame();

    [GeneratedRegex(@"\bfrom-name=""(?<name>[^""]*)""")]
    private static partial Regex SenderName();

    [GeneratedRegex(@"\bfrom=""(?<id>[^""]*)""")]
    private static partial Regex SenderId();

    [GeneratedRegex(@"<task-id>\s*(?<id>[^<\s]+)\s*</task-id>")]
    private static partial Regex TaskId();

    [GeneratedRegex(@"<status>\s*(?<status>[a-z]+)\s*</status>")]
    private static partial Regex TaskStatus();

    [GeneratedRegex(@"(?m)^  ")]
    private static partial Regex ReportIndent();

    [GeneratedRegex(@"<(?<tag>[a-z][a-z-]*)>(?<body>.*?)</\k<tag>>", RegexOptions.Singleline)]
    private static partial Regex TaggedSection();

    [GeneratedRegex(@"</?[a-z][a-z-]*>")]
    private static partial Regex AnyTag();
}
