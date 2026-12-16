using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>The channel through which Conversations sends its commands to ClaudeSessions.</summary>
public sealed class SessionCommandPipeTests
{
    private static readonly TabId Tab = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));
    private static readonly WindowId Window = new(Guid.Parse("99999999-2222-3333-4444-555555555555"));

    /// <summary>A message reaches ClaudeSessions whole, and its outcome comes back.</summary>
    [Fact]
    public async Task Delivers_a_message_and_returns_its_outcome()
    {
        string name = PipeName();
        RecordingCommands received = new() { Prompt = PromptOutcome.AwaitingApproval };
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        PromptOutcome outcome = await new SessionCommandPipe(name).SendPromptAsync(Tab, "Deux lignes\net « accents »");

        Assert.Equal(PromptOutcome.AwaitingApproval, outcome);
        Assert.Equal(["prompt " + Tab + " Deux lignes\net « accents »"], received.Calls);
    }

    /// <summary>New windows and tabs are asked for, one command after the other.</summary>
    [Fact]
    public async Task Opens_windows_and_tabs()
    {
        string name = PipeName();
        RecordingCommands received = new() { Opening = WindowOutcome.NoSuchWindow };
        using SessionCommandPipe server = new(name);
        server.Listen(received);
        SessionCommandPipe client = new(name);

        Assert.Equal(WindowOutcome.NoSuchWindow, await client.OpenWindowAsync());
        Assert.Equal(WindowOutcome.NoSuchWindow, await client.OpenTabAsync(Window));
        Assert.Equal(WindowOutcome.NoSuchWindow, await client.ShowTabAsync(Tab));
        Assert.Equal(WindowOutcome.NoSuchWindow, await client.UpdateAsync());
        Assert.Equal(WindowOutcome.NoSuchWindow, await client.WakeAllAsync());
        Assert.Equal(WindowOutcome.NoSuchWindow, await client.OpenWindowAsync(TabKind.Ollama));
        Assert.Equal(WindowOutcome.NoSuchWindow, await client.OpenTabAsync(Window, TabKind.Ollama));
        Assert.Equal(["window", "tab " + Window, "show " + Tab, "update", "wake", "window Ollama", "tab " + Window + " Ollama"], received.Calls);
    }

    /// <summary>A window's name reaches ClaudeSessions whole, line breaks and quotes included, and its outcome comes back.</summary>
    [Fact]
    public async Task Renames_a_window()
    {
        string name = PipeName();
        RecordingCommands received = new() { Opening = WindowOutcome.NoSuchWindow };
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        WindowOutcome outcome = await new SessionCommandPipe(name).RenameWindowAsync(Window, "Safety \"plan\"\n« été »");

        Assert.Equal(WindowOutcome.NoSuchWindow, outcome);
        Assert.Equal(["rename " + Window + " Safety \"plan\"\n« été »"], received.Calls);
    }

    /// <summary>A rename without a name asks to take the name away.</summary>
    [Fact]
    public async Task Takes_a_window_name_away()
    {
        string name = PipeName();
        RecordingCommands received = new();
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        WindowOutcome outcome = await new SessionCommandPipe(name).RenameWindowAsync(Window, null);

        Assert.Equal(WindowOutcome.Done, outcome);
        Assert.Equal(["rename " + Window + " (none)"], received.Calls);
    }

    /// <summary>A rename whose window id is not one, or is missing, is left unanswered and carries nothing out.</summary>
    [Theory]
    [InlineData("""{"command":"rename","windowId":"../../etc","text":"x"}""")]
    [InlineData("""{"command":"rename","text":"x"}""")]
    public async Task Leaves_a_rename_of_no_window_unanswered(string line)
    {
        RecordingCommands received = new();

        string? answer = await SessionCommandProtocol.AnswerAsync(line, received);

        Assert.Null(answer);
        Assert.Empty(received.Calls);
    }

    /// <summary>A rewind carries the message, how far up it sits and what to restore, and its outcome comes back.</summary>
    [Fact]
    public async Task Rewinds_a_session()
    {
        string name = PipeName();
        RecordingCommands received = new();
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        RewindOutcome outcome = await new SessionCommandPipe(name).RewindAsync(Tab, "Deux lignes\net « accents »", 3, RewindMode.Conversation);

        Assert.Equal(RewindOutcome.OptionUnavailable, outcome);
        Assert.Equal(["rewind " + Tab + " Deux lignes\net « accents » 3 Conversation"], received.Calls);
    }

    /// <summary>A key reaches the tab's terminal by its name, and its outcome comes back.</summary>
    [Fact]
    public async Task Presses_a_key()
    {
        string name = PipeName();
        RecordingCommands received = new();
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        PromptOutcome outcome = await new SessionCommandPipe(name).SendKeyAsync(Tab, SessionKey.Escape);

        Assert.Equal(PromptOutcome.NotRunning, outcome);
        Assert.Equal(["key " + Tab + " Escape"], received.Calls);
    }

    /// <summary>The screen of a tab comes back whole, and characters typed reach its terminal.</summary>
    [Fact]
    public async Task Reads_the_screen_and_types()
    {
        string name = PipeName();
        RecordingCommands received = new();
        using SessionCommandPipe server = new(name);
        server.Listen(received);
        SessionCommandPipe client = new(name);

        TerminalView? screen = await client.ReadScreenAsync(Tab);
        PromptOutcome typed = await client.TypeAsync(Tab, "2");

        Assert.Equal(["❯ 1. Default", "  2. Sonnet"], screen?.Lines);
        Assert.Equal(80, screen?.Columns);
        Assert.Equal(PromptOutcome.Sent, typed);
        Assert.Equal(["screen " + Tab, "type " + Tab + " 2"], received.Calls);
    }

    /// <summary>An update asked from Conversations is checked, followed and applied through the pipe, with what the user needs to decide.</summary>
    [Fact]
    public async Task Carries_an_update_asked_from_conversations()
    {
        string name = PipeName();
        RecordingCommands received = new();
        using SessionCommandPipe server = new(name);
        server.Listen(received);
        SessionCommandPipe client = new(name);

        UpdateStatus? checking = await client.CheckUpdateAsync();
        UpdateStatus? found = await client.ReadUpdateStatusAsync();
        UpdateStatus? building = await client.ApplyUpdateAsync("abc123", UpdateTarget.ClaudeSessions);

        Assert.Equal(UpdateState.Checking, checking?.State);
        Assert.Equal(("abc123", 2), (found?.Head, found?.UncommittedFiles));
        Assert.Equal(["feat: « menus »"], found?.Changes);
        Assert.Equal(["Branché"], found?.BusySessions);
        Assert.Equal(UpdateState.Building, building?.State);
        Assert.Equal(["updatecheck", "updatestatus", "updateapply abc123"], received.Calls);
    }

    /// <summary>An update of Conversations alone goes by its own command, which an older ClaudeSessions leaves unanswered.</summary>
    [Fact]
    public async Task Carries_an_update_of_conversations_alone()
    {
        string name = PipeName();
        RecordingCommands received = new();
        using SessionCommandPipe server = new(name);
        server.Listen(received);
        SessionCommandPipe client = new(name);

        UpdateStatus? building = await client.ApplyUpdateAsync("abc123", UpdateTarget.Conversations);

        Assert.Equal(UpdateState.Building, building?.State);
        Assert.Equal(["updateconversations abc123"], received.Calls);
    }

    /// <summary>The local model's server lists its models through ClaudeSessions, the chosen one marked.</summary>
    [Fact]
    public async Task Lists_the_local_models()
    {
        string name = PipeName();
        RecordingCommands received = new() { Models = [new("qwen3-coder:30b", "qwen3-coder:30b", "18,6 Go", true), new("qwen3:30b-48k", "qwen3:30b-48k", "", false)] };
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        IReadOnlyList<ModelChoice>? models = await new SessionCommandPipe(name).ListLocalModelsAsync();

        Assert.Equal(received.Models, models);
        Assert.Equal(["models"], received.Calls);
    }

    /// <summary>A server out of reach comes back as no list, which the menu says.</summary>
    [Fact]
    public async Task Gives_no_list_when_the_server_does_not_answer()
    {
        string name = PipeName();
        using SessionCommandPipe server = new(name);
        server.Listen(new RecordingCommands());

        Assert.Null(await new SessionCommandPipe(name).ListLocalModelsAsync());
    }

    /// <summary>A tab looked at in Conversations reaches ClaudeSessions, which answers whether a window holds it.</summary>
    [Fact]
    public async Task Marks_a_tab_seen()
    {
        string name = PipeName();
        RecordingCommands received = new() { Opening = WindowOutcome.NoSuchWindow };
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        WindowOutcome outcome = await new SessionCommandPipe(name).MarkSeenAsync(Tab);

        Assert.Equal(WindowOutcome.NoSuchWindow, outcome);
        Assert.Equal(["seen " + Tab], received.Calls);
    }

    /// <summary>Showing a conversation wakes that tab alone, apart from the command that wakes them all.</summary>
    [Fact]
    public async Task Wakes_one_tab()
    {
        string name = PipeName();
        RecordingCommands received = new() { Opening = WindowOutcome.Done };
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        WindowOutcome outcome = await new SessionCommandPipe(name).WakeAsync(Tab);

        Assert.Equal(WindowOutcome.Done, outcome);
        Assert.Equal(["waketab " + Tab], received.Calls);
    }

    /// <summary>An answer reaches ClaudeSessions whole, choices, message and remembering included.</summary>
    [Fact]
    public async Task Answers_a_dialog()
    {
        string name = PipeName();
        RecordingCommands received = new();
        using SessionCommandPipe server = new(name);
        server.Listen(received);
        SessionCommandPipe client = new(name);
        PermissionAnswer answer = new("r1", true, "pourquoi « pas »", new Dictionary<string, string> { ["Quelle couleur ?"] = "Bleu, Rouge" }, true);

        Assert.Equal(AnswerOutcome.Expired, await client.AnswerAsync(Tab, answer));
        Assert.Equal(AnswerOutcome.Done, await client.ApprovePlanAsync(Tab, autoMode: false));
        Assert.Equal(["answer " + Tab + " r1 True pourquoi « pas » Quelle couleur ?=Bleu, Rouge True", "approveplan " + Tab + " False"], received.Calls);
    }

    /// <summary>A rewind without a message or with no step up is invalid and left unanswered.</summary>
    [Theory]
    [InlineData("", 1)]
    [InlineData("texte", 0)]
    public async Task Refuses_an_invalid_rewind(string prompt, int steps)
    {
        string name = PipeName();
        RecordingCommands received = new();
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        RewindOutcome outcome = await new SessionCommandPipe(name).RewindAsync(Tab, prompt, steps, RewindMode.Code);

        Assert.Equal(RewindOutcome.Unreachable, outcome);
        Assert.Empty(received.Calls);
    }

    /// <summary>Without ClaudeSessions listening, every command is unreachable, not an error.</summary>
    [Fact]
    public async Task Reports_unreachable_without_a_listener()
    {
        SessionCommandPipe client = new(PipeName());

        Assert.Equal(PromptOutcome.Unreachable, await client.SendPromptAsync(Tab, "personne"));
        Assert.Equal(WindowOutcome.Unreachable, await client.OpenWindowAsync());
        Assert.Equal(WindowOutcome.Unreachable, await client.UpdateAsync());
        Assert.Equal(WindowOutcome.Unreachable, await client.WakeAllAsync());
        Assert.Equal(RewindOutcome.Unreachable, await client.RewindAsync(Tab, "personne", 1, RewindMode.Conversation));
        Assert.Equal(PromptOutcome.Unreachable, await client.SendKeyAsync(Tab, SessionKey.Escape));
        Assert.Equal(WindowOutcome.Unreachable, await client.MarkSeenAsync(Tab));
        Assert.Equal(WindowOutcome.Unreachable, await client.RenameWindowAsync(Window, "personne"));
    }

    /// <summary>Commands that take every instance of the pipe at once leave it listening for the next one.</summary>
    /// <param name="clients">How many commands arrive together.</param>
    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public async Task Keeps_listening_after_a_burst(int clients)
    {
        string name = PipeName();
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RecordingCommands received = new() { Held = held.Task };
        using SessionCommandPipe server = new(name);
        server.Listen(received);

        Task<PromptOutcome>[] burst = [.. Enumerable.Range(0, clients).Select(_ => new SessionCommandPipe(name).SendPromptAsync(Tab, "rafale"))];
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        held.SetResult();
        await Task.WhenAll(burst);

        Assert.Equal(PromptOutcome.Sent, await new SessionCommandPipe(name).SendPromptAsync(Tab, "après"));
    }

    private static string PipeName()
    {
        return "ClaudeSessions.Tests." + Guid.NewGuid().ToString("N");
    }

    private sealed class RecordingCommands : ISessionCommands
    {
        public PromptOutcome Prompt { get; init; } = PromptOutcome.Sent;

        public WindowOutcome Opening { get; init; } = WindowOutcome.Done;

        public Task Held { get; init; } = Task.CompletedTask;

        public List<string> Calls { get; } = [];

        public IReadOnlyList<ModelChoice>? Models { get; init; }

        public Task<IReadOnlyList<ModelChoice>?> ListLocalModelsAsync()
        {
            Calls.Add("models");
            return Task.FromResult(Models);
        }

        public async Task<PromptOutcome> SendPromptAsync(TabId tabId, string text)
        {
            Calls.Add($"prompt {tabId} {text}");
            await Held;
            return Prompt;
        }

        public Task<WindowOutcome> ShowTabAsync(TabId tabId)
        {
            Calls.Add($"show {tabId}");
            return Task.FromResult(Opening);
        }

        public Task<WindowOutcome> OpenWindowAsync(TabKind kind = TabKind.Claude)
        {
            Calls.Add(kind == TabKind.Claude ? "window" : $"window {kind}");
            return Task.FromResult(Opening);
        }

        public Task<WindowOutcome> OpenTabAsync(WindowId windowId, TabKind kind = TabKind.Claude)
        {
            Calls.Add(kind == TabKind.Claude ? $"tab {windowId}" : $"tab {windowId} {kind}");
            return Task.FromResult(Opening);
        }

        public Task<WindowOutcome> RenameWindowAsync(WindowId windowId, string? name)
        {
            Calls.Add($"rename {windowId} {name ?? "(none)"}");
            return Task.FromResult(Opening);
        }

        public Task<WindowOutcome> UpdateAsync()
        {
            Calls.Add("update");
            return Task.FromResult(Opening);
        }

        public Task<WindowOutcome> WakeAllAsync()
        {
            Calls.Add("wake");
            return Task.FromResult(Opening);
        }

        public Task<RewindOutcome> RewindAsync(TabId tabId, string prompt, int steps, RewindMode mode)
        {
            Calls.Add($"rewind {tabId} {prompt} {steps} {mode}");
            return Task.FromResult(RewindOutcome.OptionUnavailable);
        }

        public Task<PromptOutcome> SendKeyAsync(TabId tabId, SessionKey key)
        {
            Calls.Add($"key {tabId} {key}");
            return Task.FromResult(PromptOutcome.NotRunning);
        }

        public Task<AnswerOutcome> AnswerAsync(TabId tabId, PermissionAnswer answer)
        {
            string answers = string.Join(";", (answer.Answers ?? new Dictionary<string, string>()).Select(pair => pair.Key + "=" + pair.Value));
            Calls.Add($"answer {tabId} {answer.PromptId} {answer.Allow} {answer.Message} {answers} {answer.Remember}");
            return Task.FromResult(AnswerOutcome.Expired);
        }

        public Task<AnswerOutcome> ApprovePlanAsync(TabId tabId, bool autoMode)
        {
            Calls.Add($"approveplan {tabId} {autoMode}");
            return Task.FromResult(AnswerOutcome.Done);
        }

        public Task<TerminalView?> ReadScreenAsync(TabId tabId)
        {
            Calls.Add($"screen {tabId}");
            return Task.FromResult<TerminalView?>(new TerminalView(["❯ 1. Default", "  2. Sonnet"], 80));
        }

        public Task<PromptOutcome> TypeAsync(TabId tabId, string text)
        {
            Calls.Add($"type {tabId} {text}");
            return Task.FromResult(PromptOutcome.Sent);
        }

        public Task<UpdateStatus?> CheckUpdateAsync()
        {
            Calls.Add("updatecheck");
            return Task.FromResult<UpdateStatus?>(UpdateStatus.Of(UpdateState.Checking));
        }

        public Task<UpdateStatus?> ReadUpdateStatusAsync()
        {
            Calls.Add("updatestatus");
            return Task.FromResult<UpdateStatus?>(new UpdateStatus(UpdateState.Available, "abc123", ["feat: « menus »"], 2, ["Branché"], ""));
        }

        public Task<UpdateStatus?> ApplyUpdateAsync(string head, UpdateTarget target)
        {
            Calls.Add(target == UpdateTarget.Conversations ? $"updateconversations {head}" : $"updateapply {head}");
            return Task.FromResult<UpdateStatus?>(UpdateStatus.Of(UpdateState.Building));
        }

        public Task<WindowOutcome> MarkSeenAsync(TabId tabId)
        {
            Calls.Add($"seen {tabId}");
            return Task.FromResult(Opening);
        }

        public Task<WindowOutcome> WakeAsync(TabId tabId)
        {
            Calls.Add($"waketab {tabId}");
            return Task.FromResult(Opening);
        }
    }
}
