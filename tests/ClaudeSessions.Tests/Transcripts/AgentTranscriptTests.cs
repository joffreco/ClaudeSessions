using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>Reading the subagents of a session: their ids in its transcript, their own transcripts and meta files.</summary>
public sealed class AgentTranscriptTests
{
    private const string Time = "2026-12-09T10:00:00.000Z";
    private const string Agent = "a1b1a5cb5986f668e";
    private const string Other = "ab1a2ea5d3fe648e9";
    private static readonly SessionId Session = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));

    /// <summary>
    /// An Agent call answered by a background launch carries the agent's id and says it runs in the background; one
    /// answered in the foreground carries its id and does not.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reads_the_agent_started_by_an_agent_call(bool background)
    {
        using TempFolder folder = new();
        object launch = background
            ? new { isAsync = true, status = "async_launched", agentId = Agent, description = "Revue A" }
            : new { status = "completed", agentId = Agent, agentType = "general-purpose" };
        Write(folder, Prompt("p1", null, "Vas-y"), Reply("a1", "p1", "m1", Use("t1", "Agent", new { description = "Revue A", prompt = "Relis" })), Result("r1", "a1", "t1", "Lancé", launch));

        ToolCall call = await OnlyCall(folder);

        Assert.Equal((Agent, background), (call.AgentId, call.AgentInBackground));
    }

    /// <summary>A skill run in its own agent answers its Skill call with forked and background, and carries the agent's id.</summary>
    [Fact]
    public async Task Reads_the_agent_of_a_skill_run_in_its_own_agent()
    {
        using TempFolder folder = new();
        object forked = new { commandName = "regard-neuf", status = "forked", background = true, agentId = Agent, success = true };
        Write(folder, Prompt("p1", null, "Vérifie"), Reply("a1", "p1", "m1", Use("t1", "Skill", new { skill = "regard-neuf" })), Result("r1", "a1", "t1", "Lancé", forked));

        ToolCall call = await OnlyCall(folder);

        Assert.Equal((Agent, true), (call.AgentId, call.AgentInBackground));
    }

    /// <summary>Other tools carry no agent, and an Agent result without an id carries none either.</summary>
    [Theory]
    [InlineData("Bash", null)]
    [InlineData("Agent", "b9ec1d93b")]
    public async Task Reads_no_agent_where_there_is_none(string tool, string? id)
    {
        using TempFolder folder = new();
        object result = id is null ? new { stdout = "ok" } : new { isAsync = true, status = "async_launched", agentId = id };
        Write(folder, Prompt("p1", null, "Vas-y"), Reply("a1", "p1", "m1", Use("t1", tool, new { command = "ls" })), Result("r1", "a1", "t1", "ok", result));

        ToolCall call = await OnlyCall(folder);

        Assert.Null(call.AgentId);
    }

    /// <summary>A message sent to an agent names it; one sent to a session by its name names no agent.</summary>
    [Theory]
    [InlineData(Agent, Agent)]
    [InlineData("safety plan master", null)]
    public async Task Reads_who_a_message_is_sent_to(string to, string? agent)
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Relance"), Reply("a1", "p1", "m1", Use("t1", "SendMessage", new { to, message = "Corrige" })));

        ToolCall call = await OnlyCall(folder);

        Assert.Equal(agent, call.MessagedAgentId);
    }

    /// <summary>
    /// The end of background tasks names its agents and their status, whether it comes as a queued attachment or as a
    /// user line; a resumed session's notice names several at once, and a shell's id is not an agent's.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reads_the_agents_an_end_of_tasks_names(bool attachment)
    {
        using TempFolder folder = new();
        string text = $"<task-notification>\n<task-id>{Other}</task-id>\n<task-id>bk1c9a2e1</task-id>\n<task-id>{Agent}</task-id>\n<status>stopped</status>\n<summary>2 background agents didn't finish before the previous session ended</summary>\n</task-notification>";
        Write(folder, Prompt("p1", null, "Reprends"), attachment ? Queued("q1", "p1", text) : Prompt("n1", "p1", text));

        Notice notice = Assert.IsType<Notice>((await Read(folder)).Entries[^1]);

        Assert.Equal([Other, Agent], notice.AgentIds!);
        Assert.Equal("stopped", notice.AgentStatus);
        Assert.Contains("didn't finish", notice.Text, StringComparison.Ordinal);
    }

    /// <summary>The end of a shell alone names no agent and stays a plain notice with its text.</summary>
    [Fact]
    public async Task Keeps_the_end_of_a_shell_a_plain_notice()
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Lance"), Queued("q1", "p1", "<task-notification>\n<task-id>bk1c9a2e1</task-id>\n<status>failed</status>\n<summary>Background command failed</summary>\n</task-notification>"));

        Notice notice = Assert.IsType<Notice>((await Read(folder)).Entries[^1]);

        Assert.Equal((null, null, "bk1c9a2e1\nfailed\nBackground command failed"), (notice.AgentIds, notice.AgentStatus, notice.Text));
    }

    /// <summary>A subagent's report carries its id; a message of another session, whose sender is a socket, carries none.</summary>
    [Theory]
    [InlineData($"<agent-message from=\"{Agent}\">\n[Subagent hand-back] The report follows:\n  Fait.\n</agent-message>", Agent)]
    [InlineData("<cross-session-message from=\"uds:/run/user/1000/cc-socks/1.sock\" from-name=\"2fa runner3\">\nSalut\n</cross-session-message>", null)]
    public async Task Reads_the_agent_a_report_comes_from(string text, string? agent)
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Vas-y"), Queued("q1", "p1", text));

        AgentMessage message = Assert.IsType<AgentMessage>((await Read(folder)).Entries[^1]);

        Assert.Equal(agent, message.AgentId);
    }

    /// <summary>
    /// A subagent's own transcript, all of its lines sidechain ones, reads whole with its tool results attached to
    /// their calls, and as its last entries; its api-request lines are left out.
    /// </summary>
    [Fact]
    public async Task Reads_a_subagents_own_transcript()
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Vas-y"));
        WriteAgent(folder, Agent, Side(Prompt("s1", null, "Relis le plan")), Line(new { type = "api-request", agentId = Agent, timestamp = Time }),
            Side(Reply("s2", "s1", "m1", Use("t1", "Bash", new { command = "ls" }))), Side(Result("s3", "s2", "t1", "plan.md", null)), Side(Reply("s4", "s3", "m2", new { type = "text", text = "Rien à redire." })));
        JsonlTranscriptSource source = new(folder.Path);

        Conversation whole = (await source.ReadAgentAsync(Session, Agent))!;
        Conversation tail = (await source.ReadAgentRecentAsync(Session, Agent))!;

        Assert.Equal(["Relis le plan", "Bash:plan.md", "Rien à redire."], whole.Entries.Select(Describe));
        Assert.Equal(whole.Entries.Select(Describe), tail.Entries.Select(Describe));
    }

    /// <summary>An agent's meta gives its kind, what it does, its model, its flags and when it was written.</summary>
    [Fact]
    public async Task Reads_a_subagents_meta()
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Vas-y"));
        string path = folder.Write($"-home-joff-Sources/{Session}/subagents/agent-{Agent}.meta.json",
            Line(new { agentType = "general-purpose", description = "Revue A", model = "sonnet", finished = true, toolUseId = "t1" }));
        DateTimeOffset written = new(2026, 12, 9, 10, 0, 7, TimeSpan.Zero);
        File.SetLastWriteTimeUtc(path, written.UtcDateTime);

        AgentMeta? meta = await new JsonlTranscriptSource(folder.Path).ReadAgentMetaAsync(Session, Agent);

        Assert.Equal(new AgentMeta("general-purpose", "Revue A", "sonnet", true, false, written), meta);
    }

    /// <summary>An id that is not an agent's never reaches a path: no file is read, even one that exists there.</summary>
    [Theory]
    [InlineData("../../secret")]
    [InlineData("a1b1a5cb5986f668e/../x")]
    [InlineData("A1B1A5CB5986F668E")]
    [InlineData("")]
    [InlineData("a1b1a5cb5986f668e\n")]
    public async Task Refuses_an_id_that_is_not_an_agents(string id)
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Vas-y"));
        folder.Write("secret.meta.json", Line(new { agentType = "volé" }));
        JsonlTranscriptSource source = new(folder.Path);

        object?[] read = [await source.ReadAgentAsync(Session, id), await source.ReadAgentRecentAsync(Session, id), await source.ReadAgentMetaAsync(Session, id)];

        Assert.All(read, Assert.Null);
    }

    /// <summary>An agent without files, or a session without a transcript, reads as nothing.</summary>
    [Fact]
    public async Task Reads_nothing_of_an_agent_without_files()
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Vas-y"));
        JsonlTranscriptSource source = new(folder.Path);

        object?[] read = [await source.ReadAgentAsync(Session, Agent), await source.ReadAgentMetaAsync(Session, Agent),
            await new JsonlTranscriptSource(Path.Combine(folder.Path, "missing")).ReadAgentAsync(Session, Agent)];

        Assert.All(read, Assert.Null);
    }

    /// <summary>The phone's snapshot of a transcript keeps the agent of each call, read back after a restart.</summary>
    [Fact]
    public async Task Keeps_the_agent_of_a_call_in_a_snapshot()
    {
        SessionId other = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));
        using TempFolder folder = new();
        using TempFolder cache = new();
        Write(folder, Prompt("p1", null, "Vas-y " + new string('x', 60_000)), Reply("a1", "p1", "m1", Use("t1", "Agent", new { description = "Revue" })),
            Result("r1", "a1", "t1", "Lancé", new { isAsync = true, status = "async_launched", agentId = Agent }));
        folder.Write($"-home-joff-Sources/{other}.jsonl", Prompt("q1", null, "Autre") + "\n");
        JsonlTranscriptSource first = new(folder.Path, snapshots: new TranscriptSnapshots(cache.Path));
        await first.ReadAsync(Session);
        await first.ReadAsync(other);

        Conversation restored = (await new JsonlTranscriptSource(folder.Path, snapshots: new TranscriptSnapshots(cache.Path)).ReadAsync(Session))!;

        ToolCall call = restored.Entries.OfType<AssistantMessage>().SelectMany(reply => reply.Blocks).OfType<ToolCall>().Single();
        Assert.Equal((Agent, true), (call.AgentId, call.AgentInBackground));
    }

    // category N/A: fringe — a broken line is the transcript reader's case, covered by JsonlTranscriptSourceTests.

    private static async Task<Conversation> Read(TempFolder folder)
    {
        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadAsync(Session);
        Assert.NotNull(conversation);
        return conversation;
    }

    private static async Task<ToolCall> OnlyCall(TempFolder folder)
    {
        return (await Read(folder)).Entries.OfType<AssistantMessage>().SelectMany(reply => reply.Blocks).OfType<ToolCall>().Single();
    }

    private static string Describe(ConversationEntry entry)
    {
        return entry switch
        {
            UserPrompt prompt => prompt.Text,
            AssistantMessage reply => string.Join("|", reply.Blocks.Select(block => block switch
            {
                AssistantText text => text.Text,
                ToolCall call => call.Name + ":" + call.Result?.Text,
                _ => "?",
            })),
            _ => entry.GetType().Name,
        };
    }

    private static void Write(TempFolder folder, params string[] lines)
    {
        folder.Write($"-home-joff-Sources/{Session}.jsonl", string.Join("\n", lines) + "\n");
    }

    private static void WriteAgent(TempFolder folder, string agentId, params string[] lines)
    {
        folder.Write($"-home-joff-Sources/{Session}/subagents/agent-{agentId}.jsonl", string.Join("\n", lines) + "\n");
    }

    private static string Line(object record)
    {
        return JsonSerializer.Serialize(record);
    }

    // The same line, as a subagent writes it in its own transcript.
    private static string Side(string line)
    {
        return line.Replace("\"isSidechain\":false", "\"isSidechain\":true", StringComparison.Ordinal);
    }

    private static string Prompt(string uuid, string? parent, string text)
    {
        return Line(new { type = "user", uuid, parentUuid = parent, isSidechain = false, timestamp = Time, message = new { role = "user", content = text } });
    }

    private static string Queued(string uuid, string parent, string prompt)
    {
        return Line(new { type = "attachment", uuid, parentUuid = parent, isSidechain = false, timestamp = Time, attachment = new { type = "queued_command", prompt } });
    }

    private static string Reply(string uuid, string parent, string messageId, object block)
    {
        return Line(new { type = "assistant", uuid, parentUuid = parent, isSidechain = false, timestamp = Time, message = new { id = messageId, role = "assistant", content = new[] { block } } });
    }

    private static string Result(string uuid, string parent, string toolUseId, string text, object? toolUseResult)
    {
        object[] content = [new { type = "tool_result", tool_use_id = toolUseId, content = text, is_error = false }];
        return toolUseResult is null
            ? Line(new { type = "user", uuid, parentUuid = parent, isSidechain = false, timestamp = Time, message = new { role = "user", content } })
            : Line(new { type = "user", uuid, parentUuid = parent, isSidechain = false, timestamp = Time, message = new { role = "user", content }, toolUseResult });
    }

    private static object Use(string id, string name, object input)
    {
        return new { type = "tool_use", id, name, input };
    }
}
