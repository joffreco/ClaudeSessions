using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.ClaudeCode;
using ClaudeSessions.Adapters.OllamaConnector;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>Reading the conversations of the tabs that chat with the local model.</summary>
public sealed class MinistralTranscriptSourceTests
{
    private static readonly SessionId Session = new(Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a"));
    private static readonly SessionId Other = new(Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000b"));

    private const string Prompt = """{"role":"user","text":"Bonjour","at":"2026-12-10T15:00:00.000+00:00"}""";
    private const string Reply = """{"role":"assistant","text":"Salut **Joff**","at":"2026-12-10T15:00:04.000+00:00","model":"ministral-3:14b","duration_ms":4000,"tools":["list_files ."]}""";

    /// <summary>A prompt, then a reply followed by the end of its turn, with its duration; a half-written line waits.</summary>
    [Fact]
    public async Task Reads_the_prompts_and_the_replies()
    {
        using TempFolder folder = new();
        string file = folder.Write(Session + ".jsonl", Prompt + "\n" + Reply + "\n{\"role\":\"user\",\"te");
        MinistralTranscriptSource source = new(folder.Path);

        Conversation? conversation = await source.ReadAsync(Session);

        Assert.NotNull(conversation);
        Assert.Equal(3, conversation.Entries.Count);
        UserPrompt prompt = Assert.IsType<UserPrompt>(conversation.Entries[0]);
        Assert.Equal(("Bonjour", new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero)), (prompt.Text, prompt.Timestamp!.Value));
        AssistantMessage reply = Assert.IsType<AssistantMessage>(conversation.Entries[1]);
        Assert.True(reply.EndsTurn);
        Assert.Equal("Salut **Joff**", Assert.IsType<AssistantText>(Assert.Single(reply.Blocks)).Text);
        Assert.Equal(prompt.Timestamp, reply.Timestamp);
        TurnEnd end = Assert.IsType<TurnEnd>(conversation.Entries[2]);
        Assert.Equal((TimeSpan.FromSeconds(4), false), (end.Duration!.Value, end.Interrupted));

        File.AppendAllText(file, "xt\":\"Encore\"}\n{\"role\":\"assistant\",\"text\":\"Coupé\",\"interrupted\":true}\npas du json\n");
        conversation = await source.ReadAsync(Session);

        Assert.Equal(6, conversation!.Entries.Count);
        Assert.Equal("Encore", Assert.IsType<UserPrompt>(conversation.Entries[3]).Text);
        Assert.True(Assert.IsType<TurnEnd>(conversation.Entries[^1]).Interrupted);
    }

    /// <summary>The reply being written shows after the prompt, as a reply that does not end its turn, until it is done.</summary>
    [Fact]
    public async Task Shows_the_reply_being_written()
    {
        using TempFolder folder = new();
        string file = folder.Write(Session + ".jsonl", Prompt + "\n");
        string draft = folder.Write(Session + ".partial.json", """{"text":"Le CH a","at":"2026-12-10T15:00:00.000+00:00"}""");
        MinistralTranscriptSource source = new(folder.Path);

        Conversation? writing = await source.ReadRecentAsync(Session);

        AssistantMessage reply = Assert.IsType<AssistantMessage>(writing!.Entries[^1]);
        Assert.Equal((2, false, "Le CH a"), (writing.Entries.Count, reply.EndsTurn, Assert.IsType<AssistantText>(Assert.Single(reply.Blocks)).Text));

        File.Delete(draft);
        File.AppendAllText(file, Reply + "\n");

        Assert.IsType<TurnEnd>((await source.ReadRecentAsync(Session))!.Entries[^1]);
        Assert.Equal(3, (await source.ReadAsync(Session))!.Entries.Count);
    }

    /// <summary>A conversation set aside by /clear and started again is read from its start; a missing one is null.</summary>
    [Fact]
    public async Task Reads_a_new_conversation_again_from_its_start()
    {
        using TempFolder folder = new();
        string file = folder.Write(Session + ".jsonl", Prompt + "\n" + Reply + "\n");
        MinistralTranscriptSource source = new(folder.Path);
        Assert.Equal(3, (await source.ReadAsync(Session))!.Entries.Count);

        File.WriteAllText(file, """{"role":"user","text":"Nouveau"}""" + "\n");

        Assert.Equal("Nouveau", Assert.IsType<UserPrompt>(Assert.Single((await source.ReadAsync(Session))!.Entries)).Text);
        Assert.Null(await source.ReadAsync(Other));
    }

    /// <summary>A Ministral tab's session reads ollama-connector's file, any other Claude Code's transcripts.</summary>
    [Fact]
    public async Task Reads_each_session_where_its_tab_keeps_it()
    {
        using TempFolder folder = new();
        folder.Write("ministral/" + Session + ".jsonl", Prompt + "\n");
        folder.Write("ministral/" + Other + ".jsonl", Prompt + "\n");
        SessionKinds kinds = new();
        kinds.Track([new ConversationTab(new TabId(Guid.NewGuid()), "Ministral", "/m", Session, new WindowId(Guid.NewGuid()), 1, null, TabKind.Ministral)]);
        TabKindTranscriptSource source = new(
            kinds,
            new JsonlTranscriptSource(Path.Combine(folder.Path, "projects")),
            new Dictionary<TabKind, ITranscriptSource> { [TabKind.Ministral] = new MinistralTranscriptSource(Path.Combine(folder.Path, "ministral")) });

        Assert.Equal("Bonjour", ((UserPrompt)(await source.ReadRecentAsync(Session))!.Entries.Single()).Text);
        Assert.Null(await source.ReadAsync(Other));
    }
}
