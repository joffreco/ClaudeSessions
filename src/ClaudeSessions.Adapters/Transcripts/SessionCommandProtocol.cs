using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// The commands of Conversations to ClaudeSessions, written the same way whatever carries them: a request is
/// one JSON line <c>{"command":…,"tabId":…,"windowId":…,"text":…}</c>, with command <c>prompt</c>, <c>show</c>,
/// <c>window</c>, <c>tab</c>, <c>ministralwindow</c>, <c>ministraltab</c> (a tab that chats with the local model through Ollama), <c>rename</c> (the name in <c>text</c>, none to take it away), <c>update</c>, <c>wake</c>, <c>seen</c>, <c>key</c> (the key's name in <c>text</c>), <c>answer</c> (the answer as JSON in <c>text</c>), <c>approveplan</c> (<c>auto</c> or <c>manual</c> in <c>text</c>), <c>type</c> (the characters in <c>text</c>), <c>screen</c>, <c>models</c> (the local model's server) or <c>rewind</c> (which adds <c>steps</c> and <c>mode</c>); the answer is one line holding the outcome's name, or for <c>screen</c> the screen as JSON (<c>{"Lines":[…],"Columns":…}</c>), for <c>models</c> the models as a JSON array, <c>none</c> when there is none.
/// The named pipe carries them on this computer (<see cref="SessionCommandPipe"/>), the bridge from another
/// device (<see cref="Bridge.RemoteSessionCommands"/>).
/// </summary>
public static class SessionCommandProtocol
{
    /// <summary>Longest request accepted, in characters; a longer one is dropped unanswered.</summary>
    public const int MaxRequestLength = 1_000_000;

    private const string PromptCommand = "prompt";
    private const string WindowCommand = "window";
    private const string TabCommand = "tab";
    private const string RenameCommand = "rename";
    private const string ShowCommand = "show";
    private const string UpdateCommand = "update";
    private const string WakeCommand = "wake";
    private const string RewindCommand = "rewind";
    private const string KeyCommand = "key";
    private const string AnswerCommand = "answer";
    private const string ApprovePlanCommand = "approveplan";
    private const string AutoMode = "auto";
    private const string ManualMode = "manual";
    private const string SeenCommand = "seen";
    private const string ScreenCommand = "screen";
    private const string TypeCommand = "type";
    private const string NoScreen = "none";
    private const string UpdateCheckCommand = "updatecheck";
    private const string UpdateStatusCommand = "updatestatus";
    private const string UpdateApplyCommand = "updateapply";
    private const string ModelsCommand = "models";

    // Apart from "updateapply", which an older ClaudeSessions would take as an update of every app.
    private const string UpdateConversationsCommand = "updateconversations";

    // Apart from "window" and "tab", which an older ClaudeSessions would take as opening a Claude Code session;
    // named after the model the local tabs first ran, as the devices already send them.
    private const string OllamaWindowCommand = "ministralwindow";
    private const string OllamaTabCommand = "ministraltab";

    // Apart from "wake", which an older ClaudeSessions would take as waking every tab.
    private const string WakeTabCommand = "waketab";

    /// <summary>Carries out one request line.</summary>
    /// <param name="line">The request.</param>
    /// <param name="commands">What carries the commands out.</param>
    /// <returns>The answer line, or null for an invalid request, left unanswered.</returns>
    public static async Task<string?> AnswerAsync(string line, ISessionCommands commands)
    {
        if (line.Length > MaxRequestLength)
        {
            return null;
        }
        CommandRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<CommandRequest>(line);
        }
        catch (JsonException)
        {
            return null;
        }
        return request is null ? null : await CarryOutAsync(request, commands).ConfigureAwait(false);
    }

    internal static string Prompt(TabId tabId, string text) => Line(PromptCommand, tabId.ToString(), null, text);

    internal static string Show(TabId tabId) => Line(ShowCommand, tabId.ToString(), null, null);

    internal static string Window(TabKind kind = TabKind.Claude) => Line(kind == TabKind.Ollama ? OllamaWindowCommand : WindowCommand, null, null, null);

    internal static string Tab(WindowId windowId, TabKind kind = TabKind.Claude) => Line(kind == TabKind.Ollama ? OllamaTabCommand : TabCommand, null, windowId.ToString(), null);

    internal static string Rename(WindowId windowId, string? name) => Line(RenameCommand, null, windowId.ToString(), name);

    internal static string Update() => Line(UpdateCommand, null, null, null);

    internal static string Wake() => Line(WakeCommand, null, null, null);

    internal static string Answer(TabId tabId, PermissionAnswer answer) => Line(AnswerCommand, tabId.ToString(), null, JsonSerializer.Serialize(answer));

    internal static string ApprovePlan(TabId tabId, bool autoMode) => Line(ApprovePlanCommand, tabId.ToString(), null, autoMode ? AutoMode : ManualMode);

    internal static string Key(TabId tabId, SessionKey key) => Line(KeyCommand, tabId.ToString(), null, key.ToString());

    internal static string Seen(TabId tabId) => Line(SeenCommand, tabId.ToString(), null, null);

    internal static string Screen(TabId tabId) => Line(ScreenCommand, tabId.ToString(), null, null);

    internal static string Type(TabId tabId, string text) => Line(TypeCommand, tabId.ToString(), null, text);

    internal static string Models() => Line(ModelsCommand, null, null, null);

    /// <summary>Reads the answer to <c>models</c>.</summary>
    internal static IReadOnlyList<ModelChoice>? ModelsOf(string? answer)
    {
        if (answer is null || !answer.StartsWith('['))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<ModelChoice[]>(answer) is ModelChoice[] models && Array.TrueForAll(models, model => !string.IsNullOrEmpty(model.Name)) ? models : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string CheckUpdateLine() => Line(UpdateCheckCommand, null, null, null);

    internal static string UpdateStatusLine() => Line(UpdateStatusCommand, null, null, null);

    internal static string ApplyUpdateLine(string head, UpdateTarget target) =>
        Line(target == UpdateTarget.Conversations ? UpdateConversationsCommand : UpdateApplyCommand, null, null, head);

    /// <summary>Reads the answer to an update command.</summary>
    internal static UpdateStatus? UpdateOf(string? answer)
    {
        if (answer is null || !answer.StartsWith('{'))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<UpdateStatus>(answer) is { Changes: not null, BusySessions: not null } status ? status : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads the answer to <c>screen</c>.</summary>
    internal static TerminalView? ScreenOf(string? answer)
    {
        if (answer is null || !answer.StartsWith('{'))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<TerminalView>(answer) is { Lines: not null } view ? view : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string WakeTab(TabId tabId) => Line(WakeTabCommand, tabId.ToString(), null, null);

    internal static string Rewind(TabId tabId, string prompt, int steps, RewindMode mode) =>
        JsonSerializer.Serialize(new CommandRequest(RewindCommand, tabId.ToString(), null, prompt, steps, mode.ToString()));

    /// <summary>Reads an answer line; anything else than an outcome's name means the command did not get through.</summary>
    internal static TOutcome Parse<TOutcome>(string? answer, TOutcome unreachable)
        where TOutcome : struct, Enum
    {
        return Enum.TryParse(answer, out TOutcome outcome) && Enum.IsDefined(outcome) ? outcome : unreachable;
    }

    private static string Line(string command, string? tabId, string? windowId, string? text)
    {
        return JsonSerializer.Serialize(new CommandRequest(command, tabId, windowId, text));
    }

    // Runs a valid request and returns its outcome's name; null for an invalid request, left unanswered.
    private static async Task<string?> CarryOutAsync(CommandRequest request, ISessionCommands commands)
    {
        switch (request.Command)
        {
            case PromptCommand when TabId.TryParse(request.TabId, out TabId tabId) && !string.IsNullOrWhiteSpace(request.Text):
                return (await commands.SendPromptAsync(tabId, request.Text).ConfigureAwait(false)).ToString();
            case ShowCommand when TabId.TryParse(request.TabId, out TabId shown):
                return (await commands.ShowTabAsync(shown).ConfigureAwait(false)).ToString();
            case WindowCommand:
                return (await commands.OpenWindowAsync().ConfigureAwait(false)).ToString();
            case TabCommand when WindowId.TryParse(request.WindowId, out WindowId windowId):
                return (await commands.OpenTabAsync(windowId).ConfigureAwait(false)).ToString();
            case OllamaWindowCommand:
                return (await commands.OpenWindowAsync(TabKind.Ollama).ConfigureAwait(false)).ToString();
            case OllamaTabCommand when WindowId.TryParse(request.WindowId, out WindowId ollamaWindow):
                return (await commands.OpenTabAsync(ollamaWindow, TabKind.Ollama).ConfigureAwait(false)).ToString();
            case RenameCommand when WindowId.TryParse(request.WindowId, out WindowId renamed):
                return (await commands.RenameWindowAsync(renamed, request.Text).ConfigureAwait(false)).ToString();
            case UpdateCommand:
                return (await commands.UpdateAsync().ConfigureAwait(false)).ToString();
            case WakeCommand:
                return (await commands.WakeAllAsync().ConfigureAwait(false)).ToString();
            case SeenCommand when TabId.TryParse(request.TabId, out TabId seen):
                return (await commands.MarkSeenAsync(seen).ConfigureAwait(false)).ToString();
            case WakeTabCommand when TabId.TryParse(request.TabId, out TabId woken):
                return (await commands.WakeAsync(woken).ConfigureAwait(false)).ToString();
            case AnswerCommand when TabId.TryParse(request.TabId, out TabId answered) && AnswerOf(request.Text) is PermissionAnswer answer:
                return (await commands.AnswerAsync(answered, answer).ConfigureAwait(false)).ToString();
            case ApprovePlanCommand when TabId.TryParse(request.TabId, out TabId planned) && request.Text is AutoMode or ManualMode:
                return (await commands.ApprovePlanAsync(planned, request.Text == AutoMode).ConfigureAwait(false)).ToString();
            case KeyCommand when TabId.TryParse(request.TabId, out TabId pressed) && Enum.TryParse(request.Text, out SessionKey key) && Enum.IsDefined(key):
                return (await commands.SendKeyAsync(pressed, key).ConfigureAwait(false)).ToString();
            case UpdateCheckCommand:
                return Json(await commands.CheckUpdateAsync().ConfigureAwait(false));
            case UpdateStatusCommand:
                return Json(await commands.ReadUpdateStatusAsync().ConfigureAwait(false));
            case UpdateApplyCommand when !string.IsNullOrEmpty(request.Text):
                return Json(await commands.ApplyUpdateAsync(request.Text, UpdateTarget.ClaudeSessions).ConfigureAwait(false));
            case UpdateConversationsCommand when !string.IsNullOrEmpty(request.Text):
                return Json(await commands.ApplyUpdateAsync(request.Text, UpdateTarget.Conversations).ConfigureAwait(false));
            case ModelsCommand:
                return await commands.ListLocalModelsAsync().ConfigureAwait(false) is IReadOnlyList<ModelChoice> models ? JsonSerializer.Serialize(models) : NoScreen;
            case ScreenCommand when TabId.TryParse(request.TabId, out TabId watched):
                return await commands.ReadScreenAsync(watched).ConfigureAwait(false) is TerminalView view ? JsonSerializer.Serialize(view) : NoScreen;
            case TypeCommand when TabId.TryParse(request.TabId, out TabId typed) && !string.IsNullOrEmpty(request.Text):
                return (await commands.TypeAsync(typed, request.Text).ConfigureAwait(false)).ToString();
            case RewindCommand when TabId.TryParse(request.TabId, out TabId rewound) && !string.IsNullOrEmpty(request.Text)
                && request.Steps is > 0 and int steps && Enum.TryParse(request.Mode, out RewindMode mode) && Enum.IsDefined(mode):
                return (await commands.RewindAsync(rewound, request.Text, steps, mode).ConfigureAwait(false)).ToString();
            default:
                return null;
        }
    }

    private static string Json(UpdateStatus? status) => status is null ? NoScreen : JsonSerializer.Serialize(status);

    private static PermissionAnswer? AnswerOf(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<PermissionAnswer>(text) is { PromptId.Length: > 0 } answer ? answer : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record CommandRequest(string Command, string? TabId, string? WindowId, string? Text, int? Steps = null, string? Mode = null);
}
