using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// The dialogs of Claude Code the hook offers to Conversations, next to the hook records: the hook writes
/// <c>&lt;tab_id&gt;.request.json</c> (<c>{id, tool_name, tool_input, permission_suggestions, session_id}</c>) and
/// waits for <c>&lt;tab_id&gt;.answer.json</c> (<c>{id, decision}</c>), whose decision it hands to Claude Code as the
/// answer of its <c>PermissionRequest</c> hook. Conversations reads the requests, here or through the bridge;
/// ClaudeSessions writes the answers, on this computer only.
/// </summary>
public sealed class PermissionPromptFiles : IPermissionPrompts
{
    /// <summary>Largest request read, in bytes: a plan can be long.</summary>
    public const int MaxRequestBytes = 1024 * 1024;

    /// <summary>
    /// Age beyond which a request is left aside: the hook gives up after an hour, so an older request was left by a
    /// hook that was killed before it could remove it.
    /// </summary>
    public static readonly TimeSpan MaxRequestAge = TimeSpan.FromMinutes(65);

    private const string RequestSuffix = ".request.json";
    private const string AnswerSuffix = ".answer.json";

    private readonly string _directory;
    private readonly IFileAccess _files;

    /// <summary>Reads and answers the requests of a folder of hook records.</summary>
    /// <param name="directory">The folder of the hook records.</param>
    /// <param name="files">How files are read; on this computer by default.</param>
    public PermissionPromptFiles(string directory, IFileAccess? files = null)
    {
        _directory = directory;
        _files = files ?? LocalFileAccess.Instance;
    }

    /// <inheritdoc />
    public Task<PermissionPrompt?> ReadAsync(TabId tabId)
    {
        return Task.Run(() => RequestOf(tabId) is JsonObject request ? PromptOf(request) : null);
    }

    /// <summary>Tells whether Claude Code shows a dialog in a tab's session, whose answer the hook waits for.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True while the hook waits; a message typed meanwhile would land in the dialog.</returns>
    public bool IsWaiting(TabId tabId)
    {
        return RequestOf(tabId) is JsonObject request && PromptOf(request) is not null;
    }

    /// <summary>Hands the user's answer to the hook that waits for it, on this computer.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="answer">The answer.</param>
    /// <returns>True when the request still waits and the answer was written.</returns>
    public bool Answer(TabId tabId, PermissionAnswer answer)
    {
        if (RequestOf(tabId) is not JsonObject request || (string?)request["id"] != answer.PromptId)
        {
            return false;
        }
        JsonObject document = new() { ["id"] = answer.PromptId, ["decision"] = DecisionOf(request, answer) };
        string path = Path.Combine(_directory, tabId + AnswerSuffix);
        string temporary = Path.Combine(_directory, "." + tabId + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temporary, document.ToJsonString());
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            File.Delete(temporary);
            return false;
        }
    }

    /// <summary>The decision Claude Code expects from a <c>PermissionRequest</c> hook, for an answer.</summary>
    /// <param name="request">The request answered.</param>
    /// <param name="answer">The answer.</param>
    /// <returns>The decision.</returns>
    public static JsonObject DecisionOf(JsonObject request, PermissionAnswer answer)
    {
        if (!answer.Allow)
        {
            JsonObject deny = new() { ["behavior"] = "deny" };
            if (!string.IsNullOrWhiteSpace(answer.Message))
            {
                deny["message"] = answer.Message;
            }
            return deny;
        }
        JsonObject allow = new() { ["behavior"] = "allow" };
        if (answer.Answers is { Count: > 0 } answers && request["tool_input"] is JsonObject input)
        {
            JsonObject updated = (JsonObject)input.DeepClone();
            JsonObject given = [];
            foreach ((string question, string choice) in answers)
            {
                given[question] = choice;
            }
            updated["answers"] = given;
            allow["updatedInput"] = updated;
        }
        if (answer.Remember && request["permission_suggestions"] is JsonArray { Count: > 0 } suggestions)
        {
            allow["updatedPermissions"] = suggestions.DeepClone();
        }
        return allow;
    }

    /// <summary>Reads a request as the hook wrote it.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The dialog, or null when the request lacks its id or its tool.</returns>
    public static PermissionPrompt? PromptOf(JsonObject request)
    {
        if (request["id"]?.GetValueKind() != JsonValueKind.String || request["tool_name"]?.GetValueKind() != JsonValueKind.String)
        {
            return null;
        }
        string id = (string)request["id"]!;
        string tool = (string)request["tool_name"]!;
        JsonObject input = request["tool_input"] as JsonObject ?? [];
        bool canRemember = request["permission_suggestions"] is JsonArray { Count: > 0 };
        return tool switch
        {
            PermissionPrompt.QuestionTool => new PermissionPrompt(id, tool, QuestionsOf(input), null, "", "", false),
            PermissionPrompt.PlanTool => new PermissionPrompt(id, tool, [], Text(input, "plan"), "", "", false),
            _ => new PermissionPrompt(id, tool, [], null, SummaryOf(input), Text(input, "description"), canRemember),
        };
    }

    private JsonObject? RequestOf(TabId tabId)
    {
        try
        {
            FileSlice? slice = _files.Read(Path.Combine(_directory, tabId + RequestSuffix), 0, MaxRequestBytes);
            return slice is { ReachesEnd: true } && DateTimeOffset.UtcNow - slice.LastWrite <= MaxRequestAge
                ? JsonNode.Parse(slice.Data) as JsonObject
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static List<ClaudeQuestion> QuestionsOf(JsonObject input)
    {
        if (input["questions"] is not JsonArray questions)
        {
            return [];
        }
        return [.. questions.OfType<JsonObject>().Select(question => new ClaudeQuestion(
            Text(question, "question"),
            Text(question, "header"),
            [.. (question["options"] as JsonArray ?? []).OfType<JsonObject>().Select(option => new QuestionOption(Text(option, "label"), Text(option, "description")))],
            question["multiSelect"]?.GetValueKind() == JsonValueKind.True))];
    }

    // What the tool would do, in one line: a command, a file, a pattern, a URL; else its input as JSON.
    private static string SummaryOf(JsonObject input)
    {
        foreach (string key in new[] { "command", "file_path", "notebook_path", "path", "pattern", "url", "query", "prompt" })
        {
            if (Text(input, key) is { Length: > 0 } value)
            {
                return value;
            }
        }
        return input.Count == 0 ? "" : input.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string Text(JsonObject node, string key)
    {
        return node[key]?.GetValueKind() == JsonValueKind.String ? (string)node[key]! : "";
    }
}
