using System;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// The commands of Conversations to ClaudeSessions, written the same way whatever carries them: a request is
/// one JSON line <c>{"command":…,"tabId":…,"windowId":…,"text":…}</c>, with command <c>prompt</c>, <c>show</c>,
/// <c>window</c>, <c>tab</c>, <c>rename</c> (the name in <c>text</c>, none to take it away), <c>update</c>, <c>wake</c>, <c>seen</c>, <c>key</c> (the key's name in <c>text</c>), <c>answer</c> (the answer as JSON in <c>text</c>), <c>approveplan</c> (<c>auto</c> or <c>manual</c> in <c>text</c>) or <c>rewind</c> (which adds <c>steps</c> and <c>mode</c>); the answer is one line holding the outcome's name.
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

    internal static string Window() => Line(WindowCommand, null, null, null);

    internal static string Tab(WindowId windowId) => Line(TabCommand, null, windowId.ToString(), null);

    internal static string Rename(WindowId windowId, string? name) => Line(RenameCommand, null, windowId.ToString(), name);

    internal static string Update() => Line(UpdateCommand, null, null, null);

    internal static string Wake() => Line(WakeCommand, null, null, null);

    internal static string Answer(TabId tabId, PermissionAnswer answer) => Line(AnswerCommand, tabId.ToString(), null, JsonSerializer.Serialize(answer));

    internal static string ApprovePlan(TabId tabId, bool autoMode) => Line(ApprovePlanCommand, tabId.ToString(), null, autoMode ? AutoMode : ManualMode);

    internal static string Key(TabId tabId, SessionKey key) => Line(KeyCommand, tabId.ToString(), null, key.ToString());

    internal static string Seen(TabId tabId) => Line(SeenCommand, tabId.ToString(), null, null);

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
            case RewindCommand when TabId.TryParse(request.TabId, out TabId rewound) && !string.IsNullOrEmpty(request.Text)
                && request.Steps is > 0 and int steps && Enum.TryParse(request.Mode, out RewindMode mode) && Enum.IsDefined(mode):
                return (await commands.RewindAsync(rewound, request.Text, steps, mode).ConfigureAwait(false)).ToString();
            default:
                return null;
        }
    }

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
