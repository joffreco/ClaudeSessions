using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Bench;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Adapters.ClaudeCode;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Adapters.OllamaConnector;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Bridge;

/// <summary>The bridge through which another device reads the sessions' files and sends commands.</summary>
public sealed class BridgeTests : IDisposable
{
    private static readonly SessionId Session = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));
    private static readonly TabId Tab = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));

    private readonly TempFolder _home = new();
    private readonly TempFolder _certificates = new();
    private readonly RecordingCommands _commands = new();
    private readonly BridgeRoots _roots;
    private readonly BridgeCertificates _bridgeCertificates;
    private readonly BridgeServer _server;

    /// <summary>Starts a bridge on the loopback, over a folder laid out as the computer running ClaudeSessions.</summary>
    public BridgeTests()
    {
        _roots = new BridgeRoots(
            Path.Combine(_home.Path, "projects"),
            Path.Combine(_home.Path, "session-status"),
            Path.Combine(_home.Path, "session-tabs"),
            Path.Combine(_home.Path, "workspace.json"),
            Path.Combine(_home.Path, "tab-states.json"),
            Path.Combine(_home.Path, "ministral", ".conversations"),
            Path.Combine(_home.Path, "ollama-ask"));
        _bridgeCertificates = BridgeCertificates.LoadOrCreate(_certificates.Path);
        _server = new BridgeServer(_bridgeCertificates, _roots, _commands, images: new BridgeImages(Path.Combine(_home.Path, "session-images"), "/home/joff/.claude/session-images"));
        _server.Start(0, IPAddress.Loopback);
    }

    /// <summary>Stops the bridge and deletes the folders.</summary>
    public void Dispose()
    {
        _server.Dispose();
        _bridgeCertificates.Dispose();
        _home.Dispose();
        _certificates.Dispose();
    }

    /// <summary>The device learns the roots, then reads under them as it would locally.</summary>
    [Fact]
    public async Task Reads_the_files_under_the_roots()
    {
        _home.Write("workspace.json", "{\"windows\":[]}");
        _home.Write("session-status/" + Session + ".txt", "Opus | 42%");
        using BridgeConnection connection = Connect();
        RemoteFileAccess files = new(connection);

        Assert.Equal(_roots, await connection.HelloAsync());
        Assert.Equal("{\"windows\":[]}", Encoding.UTF8.GetString(files.ReadSmall(_roots.Workspace, 1024)!));
        FileSlice tail = files.Read(Path.Combine(_roots.StatusLines, Session + ".txt"), -3, 100)!;
        Assert.Equal(("42%", 7L, 10L), (Encoding.UTF8.GetString(tail.Data), tail.Offset, tail.Size));
        Assert.Null(files.Read(Path.Combine(_roots.StatusLines, "absent.txt"), 0, 100));
    }

    /// <summary>
    /// The bridge answers a watch as soon as a file the device read changes, or appears, and only after the wait while
    /// nothing changes; a re-read that finds the file other than before moves the last change.
    /// </summary>
    [Fact]
    public async Task Tells_the_device_when_a_file_it_read_changes()
    {
        string status = _home.Write("session-status/" + Session + ".txt", "Opus | 42%");
        string absent = Path.Combine(_roots.SessionRecords, Tab + ".request.json");
        using BridgeConnection connection = Connect();
        RemoteFileAccess files = new(connection);
        files.Read(status, 0, 100);
        Assert.Null(files.Read(absent, 0, 100));
        DateTimeOffset start = files.LastChange;

        Assert.Equal(FileChange.Quiet, await files.WaitAsync(TimeSpan.FromSeconds(1), default));

        Task<FileChange> waiting = files.WaitAsync(TimeSpan.FromSeconds(20), default);
        await Task.Delay(300);
        _home.Write("session-status/" + Session + ".txt", "Opus | 43% plus long");
        Assert.Equal(FileChange.Changed, await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        files.Read(status, 0, 100);
        Assert.True(files.LastChange > start);

        waiting = files.WaitAsync(TimeSpan.FromSeconds(20), default);
        _home.Write($"session-tabs/{Tab}.request.json", "{}");
        Assert.Equal(FileChange.Changed, await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    /// <summary>The device reads the conversations of the Ollama tabs, and nothing else of their workspace.</summary>
    [Fact]
    public async Task Reads_the_ollama_conversations_only()
    {
        _home.Write($"ministral/.conversations/{Session}.jsonl", "{\"role\":\"user\",\"text\":\"Bonjour\"}\n");
        string notes = _home.Write("ministral/notes.md", "privé");
        using BridgeConnection connection = Connect();
        BridgeRoots roots = await connection.HelloAsync();

        Conversation? conversation = await new OllamaTranscriptSource(roots.Ollama!, new RemoteFileAccess(connection)).ReadAsync(Session);

        Assert.Equal("Bonjour", Assert.IsType<UserPrompt>(Assert.Single(conversation!.Entries)).Text);
        Assert.Throws<IOException>(() => new RemoteFileAccess(connection).Read(notes, 0, 100));
    }

    /// <summary>The device reads the bench of second opinions in its folder, and nothing beside it.</summary>
    [Fact]
    public async Task Reads_the_bench_folder_only()
    {
        _home.Write("ollama-ask/reponses.jsonl", "{\"model\": \"qwen3:1.7b\", \"question\": \"cache\", \"answer\": \"Rien.\"}\n");
        string beside = _home.Write("ollama-ask-notes.txt", "privé");
        using BridgeConnection connection = Connect();
        BridgeRoots roots = await connection.HelloAsync();

        BenchState state = new BenchSource(roots.Bench!, new RemoteFileAccess(connection)).Read();

        Assert.Equal("Rien.", Assert.Single(state.Answers).Answer);
        Assert.Throws<IOException>(() => new RemoteFileAccess(connection).Read(beside, 0, 100));
    }

    /// <summary>The folder of the Ollama conversations goes under its former name, which devices already installed read.</summary>
    [Fact]
    public void Sends_the_ollama_folder_under_its_former_name()
    {
        string json = JsonSerializer.Serialize(_roots);

        Assert.Contains("\"Ministral\":", json, StringComparison.Ordinal);
        Assert.Equal(_roots.Ollama, JsonSerializer.Deserialize<BridgeRoots>(json)!.Ollama);
    }

    /// <summary>The device reads the tab states ClaudeSessions published, as Conversations reads them locally.</summary>
    [Fact]
    public async Task Reads_the_published_tab_states()
    {
        new TabStateFile(_roots.TabStates).Publish(new Dictionary<TabId, TabState> { [Tab] = new(TabMark.Idle, TabAttention.Finished) });
        using BridgeConnection connection = Connect();

        IReadOnlyDictionary<TabId, TabState> states = await new TabStateFile(_roots.TabStates, new RemoteFileAccess(connection)).ReadAsync();

        Assert.Equal(new TabState(TabMark.Idle, TabAttention.Finished), Assert.Single(states, state => state.Key == Tab).Value);
    }

    /// <summary>An image of a message is saved in the images folder, under a new name, and its WSL path comes back.</summary>
    [Fact]
    public async Task Saves_an_image_under_a_name_of_its_own()
    {
        byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3];
        using BridgeConnection connection = Connect();
        RemoteImageDrop drop = new(connection);

        string first = await drop.SaveAsync(png, "png");
        string second = await drop.SaveAsync(png, "png");

        Assert.StartsWith("/home/joff/.claude/session-images/", first);
        Assert.EndsWith(".png", first);
        Assert.NotEqual(first, second);
        string saved = Path.Combine(_home.Path, "session-images", first[(first.LastIndexOf('/') + 1)..]);
        Assert.Equal(png, File.ReadAllBytes(saved));
    }

    /// <summary>Anything else than an image, or a name that would climb out of the folder, is refused.</summary>
    [Fact]
    public async Task Refuses_what_is_not_an_image()
    {
        using BridgeConnection connection = Connect();
        RemoteImageDrop drop = new(connection);

        await Assert.ThrowsAsync<IOException>(() => drop.SaveAsync([1, 2, 3], "exe"));
        await Assert.ThrowsAsync<IOException>(() => drop.SaveAsync([1, 2, 3], "../../evil.png"));
        await Assert.ThrowsAsync<IOException>(() => drop.SaveAsync([], "png"));
        Assert.False(Directory.Exists(Path.Combine(_home.Path, "session-images")) && Directory.EnumerateFileSystemEntries(Path.Combine(_home.Path, "session-images")).Any());
        Assert.Empty(Directory.EnumerateFiles(_home.Path, "evil.png", SearchOption.AllDirectories));
    }

    /// <summary>Nothing outside the roots can be read, even by climbing out of them.</summary>
    [Fact]
    public void Refuses_files_outside_the_roots()
    {
        string secret = _home.Write("secret.txt", "non");
        using BridgeConnection connection = Connect();
        RemoteFileAccess files = new(connection);

        Assert.Throws<IOException>(() => files.Read(secret, 0, 100));
        Assert.Throws<IOException>(() => files.Read(Path.Combine(_roots.Projects, "..", "secret.txt"), 0, 100));
        Assert.Throws<IOException>(() => files.Find(_home.Path, "secret.txt"));
    }

    /// <summary>A transcript read through the bridge, larger than one read, gives the same conversation as read locally.</summary>
    [Fact]
    public async Task Reads_a_transcript_as_the_local_adapter_does()
    {
        string big = new('x', 100_000);
        List<string> lines = [];
        for (int index = 0; index < 60; index++)
        {
            lines.Add(Prompt("p" + index, index == 0 ? null : "p" + (index - 1), index + big));
        }
        _home.Write($"projects/-home-joff-Sources/{Session}.jsonl", string.Join("\n", lines) + "\n");
        using BridgeConnection connection = Connect();

        Conversation? remote = await new JsonlTranscriptSource(_roots.Projects, new RemoteFileAccess(connection)).ReadAsync(Session);
        Conversation? local = await new JsonlTranscriptSource(_roots.Projects).ReadAsync(Session);

        Assert.NotNull(remote);
        Assert.Equal(60, remote.Entries.Count);
        Assert.Equal(local!.Entries.Select(Text), remote.Entries.Select(Text));
    }

    /// <summary>A command reaches ClaudeSessions' commands whole, and its outcome comes back.</summary>
    [Fact]
    public async Task Relays_the_commands()
    {
        using BridgeConnection connection = Connect();
        RemoteSessionCommands commands = new(connection);

        Assert.Equal(PromptOutcome.AwaitingApproval, await commands.SendPromptAsync(Tab, "Deux lignes\net « accents »"));
        Assert.Equal(WindowOutcome.Done, await commands.WakeAllAsync());
        Assert.Equal(RewindOutcome.MessageMismatch, await commands.RewindAsync(Tab, "Fais « ça »", 2, RewindMode.CodeAndConversation));
        Assert.Equal(PromptOutcome.Sent, await commands.SendKeyAsync(Tab, SessionKey.Escape));
        Assert.Equal(WindowOutcome.Done, await commands.MarkSeenAsync(Tab));
        Assert.Equal(AnswerOutcome.Done, await commands.AnswerAsync(Tab, new PermissionAnswer("r1", true)));
        Assert.Equal("  2. Sonnet", (await commands.ReadScreenAsync(Tab))?.Lines[1]);
        Assert.Equal(PromptOutcome.Sent, await commands.TypeAsync(Tab, "sonnet"));
        Assert.Equal(["prompt " + Tab + " Deux lignes\net « accents »", "wake", "rewind " + Tab + " Fais « ça » 2 CodeAndConversation", "key " + Tab + " Escape", "seen " + Tab, "answer " + Tab + " r1 True", "screen " + Tab, "type " + Tab + " sonnet"], _commands.Calls);
    }

    /// <summary>A device whose certificate another authority signed is turned away, and so is a bridge it does not know.</summary>
    [Fact]
    public async Task Refuses_a_device_of_another_authority()
    {
        using TempFolder other = new();
        using BridgeCertificates stranger = BridgeCertificates.LoadOrCreate(other.Path);
        using X509Certificate2 strangerDevice = X509CertificateLoader.LoadPkcs12FromFile(other.File(BridgeCertificates.DeviceFile), null);
        using X509Certificate2 authority = X509CertificateLoader.LoadCertificateFromFile(_certificates.File(BridgeCertificates.AuthorityFile));
        using BridgeConnection impostor = new("127.0.0.1", _server.Port, strangerDevice, authority);

        Assert.Equal(PromptOutcome.Unreachable, await new RemoteSessionCommands(impostor).SendPromptAsync(Tab, "intrus"));
        Assert.Empty(_commands.Calls);

        using X509Certificate2 device = X509CertificateLoader.LoadPkcs12FromFile(_certificates.File(BridgeCertificates.DeviceFile), null);
        using X509Certificate2 strangerAuthority = X509CertificateLoader.LoadCertificateFromFile(other.File(BridgeCertificates.AuthorityFile));
        using BridgeConnection misled = new("127.0.0.1", _server.Port, device, strangerAuthority);
        await Assert.ThrowsAsync<IOException>(misled.HelloAsync);
    }

    /// <summary>The certificates are made once and kept.</summary>
    [Fact]
    public void Keeps_the_certificates_it_made()
    {
        using BridgeCertificates again = BridgeCertificates.LoadOrCreate(_certificates.Path);

        Assert.Equal(_bridgeCertificates.Authority.Thumbprint, again.Authority.Thumbprint);
        Assert.Equal(_bridgeCertificates.Server.Thumbprint, again.Server.Thumbprint);
        Assert.True(again.Server.HasPrivateKey);
    }

    private BridgeConnection Connect()
    {
        X509Certificate2 device = X509CertificateLoader.LoadPkcs12FromFile(_certificates.File(BridgeCertificates.DeviceFile), null);
        X509Certificate2 authority = X509CertificateLoader.LoadCertificateFromFile(_certificates.File(BridgeCertificates.AuthorityFile));
        return new BridgeConnection("127.0.0.1", _server.Port, device, authority);
    }

    private static string Text(ConversationEntry entry)
    {
        return entry is UserPrompt prompt ? prompt.Text : entry.GetType().Name;
    }

    private static string Prompt(string uuid, string? parent, string text)
    {
        return JsonSerializer.Serialize(new { type = "user", uuid, parentUuid = parent, isSidechain = false, timestamp = "2026-11-12T10:00:00.000Z", message = new { role = "user", content = text } });
    }

    private sealed class RecordingCommands : ISessionCommands
    {
        public List<string> Calls { get; } = [];

        public Task<PromptOutcome> SendPromptAsync(TabId tabId, string text)
        {
            Calls.Add($"prompt {tabId} {text}");
            return Task.FromResult(PromptOutcome.AwaitingApproval);
        }

        public Task<WindowOutcome> ShowTabAsync(TabId tabId) => Record($"show {tabId}");

        public Task<WindowOutcome> OpenWindowAsync(TabKind kind = TabKind.Claude) => Record(kind == TabKind.Claude ? "window" : $"window {kind}");

        public Task<WindowOutcome> OpenTabAsync(WindowId windowId, TabKind kind = TabKind.Claude) => Record(kind == TabKind.Claude ? $"tab {windowId}" : $"tab {windowId} {kind}");

        public Task<WindowOutcome> RenameWindowAsync(WindowId windowId, string? name) => Record($"rename {windowId} {name}");

        public Task<WindowOutcome> UpdateAsync() => Record("update");

        public Task<WindowOutcome> WakeAllAsync() => Record("wake");

        public Task<RewindOutcome> RewindAsync(TabId tabId, string prompt, int steps, RewindMode mode)
        {
            Calls.Add($"rewind {tabId} {prompt} {steps} {mode}");
            return Task.FromResult(RewindOutcome.MessageMismatch);
        }

        public Task<PromptOutcome> SendKeyAsync(TabId tabId, SessionKey key)
        {
            Calls.Add($"key {tabId} {key}");
            return Task.FromResult(PromptOutcome.Sent);
        }

        public Task<AnswerOutcome> AnswerAsync(TabId tabId, PermissionAnswer answer)
        {
            Calls.Add($"answer {tabId} {answer.PromptId} {answer.Allow}");
            return Task.FromResult(AnswerOutcome.Done);
        }

        public Task<AnswerOutcome> ApprovePlanAsync(TabId tabId, bool autoMode)
        {
            Calls.Add($"approveplan {tabId} {autoMode}");
            return Task.FromResult(AnswerOutcome.Expired);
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
            Calls.Add($"updateapply {head}");
            return Task.FromResult<UpdateStatus?>(UpdateStatus.Of(UpdateState.Building));
        }

        public Task<WindowOutcome> MarkSeenAsync(TabId tabId) => Record($"seen {tabId}");

        public Task<IReadOnlyList<ModelChoice>?> ListLocalModelsAsync()
        {
            Calls.Add("models");
            return Task.FromResult<IReadOnlyList<ModelChoice>?>(null);
        }

        public Task<WindowOutcome> WakeAsync(TabId tabId) => Record($"waketab {tabId}");

        private Task<WindowOutcome> Record(string call)
        {
            Calls.Add(call);
            return Task.FromResult(WindowOutcome.Done);
        }
    }
}
