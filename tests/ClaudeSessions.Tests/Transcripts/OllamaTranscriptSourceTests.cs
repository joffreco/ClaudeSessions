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
public sealed class OllamaTranscriptSourceTests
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
        OllamaTranscriptSource source = new(folder.Path);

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
        OllamaTranscriptSource source = new(folder.Path);

        Conversation? writing = await source.ReadRecentAsync(Session);

        AssistantMessage reply = Assert.IsType<AssistantMessage>(writing!.Entries[^1]);
        Assert.Equal((2, false, "Le CH a"), (writing.Entries.Count, reply.EndsTurn, Assert.IsType<AssistantText>(Assert.Single(reply.Blocks)).Text));

        File.Delete(draft);
        File.AppendAllText(file, Reply + "\n");

        Assert.IsType<TurnEnd>((await source.ReadRecentAsync(Session))!.Entries[^1]);
        Assert.Equal(3, (await source.ReadAsync(Session))!.Entries.Count);
    }

    /// <summary>
    /// A tool call of the thread is measured on the result the model read, not the raw response shown under it, and
    /// once the next model call comes, it carries exactly what it added to the context: the difference of the two
    /// calls' counts.
    /// </summary>
    [Fact]
    public async Task Gives_a_tool_call_of_the_thread_the_tokens_it_added()
    {
        using TempFolder folder = new();
        const string Question = """{"time":"2026-12-14T05:00:00.000+00:00","kind":"question","model":"qwen3:30b","messages":[{"role":"user","content":"Le CH ?"}]}""";
        const string Asking = """{"time":"2026-12-14T05:00:10.000+00:00","kind":"model","content":"","tool_calls":[{}],"figures":{"prompt_eval_count":2704,"eval_count":944}}""";
        string tool = $$$"""{"time":"2026-12-14T05:00:16.000+00:00","kind":"tool","name":"web_search","arguments":{"query":"CH"},"result":"1. Ducks 4, Canadiens 3","http":{"request":"GET /search","response":"{{{new string('x', 48000)}}}"}}""";
        string file = folder.Write(Session + ".detail.jsonl", Question + "\n" + Asking + "\n" + tool + "\n");
        OllamaTranscriptSource source = new(folder.Path);

        Conversation? waiting = await source.ReadAgentAsync(Session, TabKindTraits.Ollama.ThreadAgentId!);

        AssistantMessage shown = Assert.IsType<AssistantMessage>(waiting!.Entries[^1]);
        ToolCall call = Assert.IsType<ToolCall>(Assert.Single(shown.Blocks));
        Assert.Contains("── Réponse ──", call.Result!.Text);
        Assert.Equal(("1. Ducks 4, Canadiens 3".Length + 1, (int?)null), (call.Result.Measured.Characters, shown.AddedTokens));

        File.AppendAllText(file, """{"time":"2026-12-14T05:00:30.000+00:00","kind":"model","content":"Les Ducks ont gagné 4-3.","figures":{"prompt_eval_count":4156,"eval_count":355}}""" + "\n");
        Conversation? done = await source.ReadAgentAsync(Session, TabKindTraits.Ollama.ThreadAgentId!);

        AssistantMessage calls = done!.Entries.OfType<AssistantMessage>().Single(entry => entry.Blocks.Any(block => block is ToolCall));
        Assert.Equal(1452, calls.AddedTokens);
        ContextCost cost = ContextCost.Of([.. calls.Blocks.OfType<ToolCall>()], calls)!;
        Assert.Equal((1452, true), (cost.Tokens, cost.Exact));
        Assert.Equal("Les Ducks ont gagné 4-3.", Assert.IsType<AssistantText>(Assert.Single(Assert.IsType<AssistantMessage>(done.Entries[^2]).Blocks)).Text);
    }

    /// <summary>The summary that stands for the messages before it marks where the conversation was compacted.</summary>
    [Fact]
    public void Reads_a_summary_as_the_point_of_compaction()
    {
        IReadOnlyList<ConversationEntry> entries = OllamaTranscriptSource.EntriesOf("""{"role":"summary","text":"On a parlé du CH.","at":"2026-12-10T15:00:00.000+00:00","context":28010}"""u8);

        CompactionMarker marker = Assert.IsType<CompactionMarker>(Assert.Single(entries));
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero), marker.Timestamp);
    }

    /// <summary>A conversation set aside by /clear and started again is read from its start; a missing one is null.</summary>
    [Fact]
    public async Task Reads_a_new_conversation_again_from_its_start()
    {
        using TempFolder folder = new();
        string file = folder.Write(Session + ".jsonl", Prompt + "\n" + Reply + "\n");
        OllamaTranscriptSource source = new(folder.Path);
        Assert.Equal(3, (await source.ReadAsync(Session))!.Entries.Count);

        File.WriteAllText(file, """{"role":"user","text":"Nouveau"}""" + "\n");

        Assert.Equal("Nouveau", Assert.IsType<UserPrompt>(Assert.Single((await source.ReadAsync(Session))!.Entries)).Text);
        Assert.Null(await source.ReadAsync(Other));
    }

    /// <summary>A conversation /resume puts in place of a shorter one is read whole, not from where the old one ended.</summary>
    [Fact]
    public async Task Reads_a_longer_conversation_put_in_its_place_from_its_start()
    {
        using TempFolder folder = new();
        string file = folder.Write(Session + ".jsonl", """{"role":"user","text":"Court"}""" + "\n");
        OllamaTranscriptSource source = new(folder.Path);
        Assert.Single((await source.ReadAsync(Session))!.Entries);

        File.WriteAllText(file, """{"role":"user","text":"Reprise d'une conversation plus longue"}""" + "\n" + Reply + "\n");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));

        IReadOnlyList<ConversationEntry> entries = (await source.ReadAsync(Session))!.Entries;
        Assert.Equal("Reprise d'une conversation plus longue", Assert.IsType<UserPrompt>(entries[0]).Text);
        Assert.Equal(3, entries.Count);
    }

    /// <summary>An Ollama tab's session reads ollama-connector's file, any other Claude Code's transcripts.</summary>
    [Fact]
    public async Task Reads_each_session_where_its_tab_keeps_it()
    {
        using TempFolder folder = new();
        folder.Write("ministral/" + Session + ".jsonl", Prompt + "\n");
        folder.Write("ministral/" + Other + ".jsonl", Prompt + "\n");
        SessionKinds kinds = new();
        kinds.Track([new ConversationTab(new TabId(Guid.NewGuid()), "Ollama", "/m", Session, new WindowId(Guid.NewGuid()), 1, null, TabKind.Ollama)]);
        TabKindTranscriptSource source = new(
            kinds,
            new JsonlTranscriptSource(Path.Combine(folder.Path, "projects")),
            new Dictionary<TabKind, ITranscriptSource> { [TabKind.Ollama] = new OllamaTranscriptSource(Path.Combine(folder.Path, "ministral")) });

        Assert.Equal("Bonjour", ((UserPrompt)(await source.ReadRecentAsync(Session))!.Entries.Single()).Text);
        Assert.Null(await source.ReadAsync(Other));
    }
}
