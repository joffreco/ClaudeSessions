using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.ClaudeCode;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>Reading Claude Code transcripts into conversations, with the shapes seen in real transcripts.</summary>
public sealed class JsonlTranscriptSourceTests
{
    private const string Time = "2026-11-12T10:00:00.000Z";
    private static readonly SessionId Session = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));
    private static readonly string[] InitialNames = ["eco", "old"];
    private static readonly string[] SecondNames = ["eco", "claude-api"];
    private static readonly string[] AddedNames = ["ecole-publish"];

    /// <summary>A prompt and its reply.</summary>
    [Fact]
    public async Task Reads_a_prompt_and_its_reply()
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Bonjour"), Reply("a1", "p1", "m1", Text("Salut")));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        Assert.Equal("Bonjour", Assert.IsType<UserPrompt>(entries[0]).Text);
        AssistantMessage reply = Assert.IsType<AssistantMessage>(entries[1]);
        Assert.Equal("Salut", Assert.IsType<AssistantText>(Assert.Single(reply.Blocks)).Text);
        Assert.Equal(2, entries.Count);
    }

    /// <summary>One reply spans one line per block; parallel results hang off their own call and are matched by id.</summary>
    [Fact]
    public async Task Groups_a_reply_and_matches_parallel_tool_results()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Liste"),
            Reply("a1", "p1", "m1", Thinking("Je regarde")),
            Reply("a2", "a1", "m1", Use("t1", "Bash")),
            Reply("a3", "a2", "m1", Use("t2", "Read")),
            Result("r1", "a2", "t1", "fichier.txt"),
            Result("r2", "a3", "t2", "contenu", error: true),
            Reply("a4", "r2", "m2", Text("Fait")));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        AssistantMessage first = Assert.IsType<AssistantMessage>(entries[1]);
        Assert.Equal("Je regarde", Assert.IsType<AssistantThinking>(first.Blocks[0]).Text);
        ToolCall bash = Assert.IsType<ToolCall>(first.Blocks[1]);
        Assert.Equal(("Bash", "fichier.txt", false), (bash.Name, bash.Result!.Text, bash.Result.IsError));
        ToolCall read = Assert.IsType<ToolCall>(first.Blocks[2]);
        Assert.Equal(("Read", true), (read.Name, read.Result!.IsError));
        Assert.Equal("Fait", Assert.IsType<AssistantText>(Assert.IsType<AssistantMessage>(entries[2]).Blocks[0]).Text);
        Assert.Equal(3, entries.Count);
    }

    /// <summary>A call whose result has not come back yet has no result.</summary>
    [Fact]
    public async Task Leaves_a_running_call_without_result()
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Teste"), Reply("a1", "p1", "m1", Use("t1", "Bash")));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        Assert.Null(Assert.IsType<ToolCall>(Assert.IsType<AssistantMessage>(entries[1]).Blocks[0]).Result);
    }

    /// <summary>After /rewind and a new prompt, the abandoned replies stay in the file but leave the conversation.</summary>
    [Fact]
    public async Task Follows_the_branch_of_the_last_prompt_after_a_rewind()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Un"),
            Reply("a1", "p1", "m1", Text("Réponse un")),
            Prompt("p2", "a1", "Deux"),
            Reply("a2", "p2", "m2", Text("Réponse deux")),
            Prompt("p3", "a1", "Deux, autrement"),
            Reply("a3", "p3", "m3", Text("Réponse trois")));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        Assert.Equal(["Un", "Réponse un", "Deux, autrement", "Réponse trois"], entries.Select(Describe));
    }

    /// <summary>A compaction boundary has no parent; the history before it stays, marked.</summary>
    [Fact]
    public async Task Keeps_the_history_before_a_compaction()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Avant"),
            Reply("a1", "p1", "m1", Text("Réponse avant")),
            Boundary("b1", "a1"),
            Line(new { type = "user", uuid = "s1", parentUuid = "b1", isSidechain = false, isCompactSummary = true, timestamp = Time, message = new { role = "user", content = "Résumé" } }),
            Prompt("p2", "s1", "Après"));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        Assert.Equal(["Avant", "Réponse avant", "[compaction]", "Après"], entries.Select(Describe));
    }

    /// <summary>Lines of other types, such as attachments, link the chain without showing.</summary>
    [Fact]
    public async Task Follows_the_chain_through_lines_that_do_not_show()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Un"),
            Line(new { type = "attachment", uuid = "x1", parentUuid = "p1", isSidechain = false, timestamp = Time, attachment = new { type = "file" } }),
            Reply("a1", "x1", "m1", Text("Réponse")));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        Assert.Equal(["Un", "Réponse"], entries.Select(Describe));
    }

    /// <summary>Subagent lines, messages meant for the model, unknown lines and broken lines stay out.</summary>
    [Fact]
    public async Task Leaves_out_what_the_user_did_not_see()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Vu"),
            Line(new { type = "mode", mode = "normal", sessionId = "x" }),
            Prompt("p2", "p1", "Rappel interne", meta: true),
            Reply("x1", "p2", "mx", Text("Sous-agent"), sidechain: true),
            "{\"type\":\"user\",\"uuid\":",
            Reply("a1", "p2", "m1", Text("Réponse")));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        Assert.Equal(["Vu", "Réponse"], entries.Select(Describe));
    }

    /// <summary>Slash commands, ! commands and their output come as tagged user lines.</summary>
    [Fact]
    public async Task Recognises_commands_and_their_output()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "<command-name>/model</command-name>\n<command-message>model</command-message>\n<command-args>sonnet</command-args>"),
            Prompt("p2", "p1", "<local-command-stdout>Modèle changé</local-command-stdout>"),
            Prompt("p3", "p2", "<bash-input>ls</bash-input>"),
            Prompt("p4", "p3", "<bash-stdout>a.txt</bash-stdout><bash-stderr></bash-stderr>"),
            Prompt("p5", "p4", "<task-notification>Tâche terminée</task-notification>"));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        SlashCommand command = Assert.IsType<SlashCommand>(entries[0]);
        Assert.Equal(("/model", "sonnet"), (command.Name, command.Arguments));
        Assert.Equal("Modèle changé", Assert.IsType<CommandOutput>(entries[1]).Text);
        Assert.Equal("ls", Assert.IsType<ShellCommand>(entries[2]).Command);
        Assert.Equal("a.txt", Assert.IsType<CommandOutput>(entries[3]).Text);
        Assert.Equal("Tâche terminée", Assert.IsType<Notice>(entries[4]).Text);
    }

    /// <summary>A subagent's report and another session's message are told from the user's prompts, without their frame.</summary>
    [Fact]
    public async Task Recognises_messages_of_other_agents()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "<agent-message from=\"a1447751dbd1356dc\">\n[Subagent hand-back] The text below is the final report of a subagent. The report follows:\n  ## Résultat\n  Deux lignes\n  du rapport\n</agent-message>"),
            Prompt("p2", "p1", "<cross-session-message from=\"uds:/run/x.sock\" from-name=\"android apps\" from-mode=\"prompting\">\nPlan prêt.\n</cross-session-message>\n\nThis came from another Claude session."));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        AgentMessage report = Assert.IsType<AgentMessage>(entries[0]);
        Assert.Equal(("", "## Résultat\nDeux lignes\ndu rapport"), (report.Sender, report.Text));
        AgentMessage message = Assert.IsType<AgentMessage>(entries[1]);
        Assert.Equal(("android apps", "Plan prêt."), (message.Sender, message.Text));
    }

    /// <summary>Command output and tool results lose the terminal's color codes, as /compact prints them.</summary>
    [Fact]
    public async Task Removes_terminal_color_codes_from_output()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "<local-command-stdout>\u001b[2mCompacted (ctrl+o to see full summary)\u001b[22m</local-command-stdout>"),
            Reply("a1", "p1", "m1", Use("t1", "Bash")),
            Result("r1", "a1", "t1", "\u001b[31mrouge\u001b[0m normal"));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        Assert.Equal("Compacted (ctrl+o to see full summary)", Assert.IsType<CommandOutput>(entries[0]).Text);
        Assert.Equal("rouge normal", Assert.IsType<ToolCall>(Assert.IsType<AssistantMessage>(entries[1]).Blocks[0]).Result!.Text);
    }

    /// <summary>The skills come from the listings Claude Code attaches: a full one, then the new ones.</summary>
    [Fact]
    public async Task Reads_the_skills_listed_to_the_model()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Line(new { type = "attachment", uuid = "x1", parentUuid = (string?)null, isSidechain = false, timestamp = Time, attachment = new { type = "skill_listing", isInitial = true, names = InitialNames, content = "- eco: Map of the repos.\n- old: Gone soon." } }),
            Line(new { type = "attachment", uuid = "x2", parentUuid = "x1", isSidechain = false, timestamp = Time, attachment = new { type = "skill_listing", isInitial = true, names = SecondNames, content = "- eco: Map of the repos.\n- claude-api: Reference.\nTRIGGER — read first." } }),
            Line(new { type = "attachment", uuid = "x3", parentUuid = "x2", isSidechain = false, timestamp = Time, attachment = new { type = "skill_listing", isInitial = false, names = AddedNames, content = "- ecole-publish: Add a page." } }),
            Prompt("p1", "x3", "Bonjour"));

        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadAsync(Session);

        Assert.NotNull(conversation);
        Assert.Equal(
            [new SkillInfo("claude-api", "Reference.\nTRIGGER — read first."), new SkillInfo("eco", "Map of the repos."), new SkillInfo("ecole-publish", "Add a page.")],
            conversation.Skills);
        Assert.Equal(["Bonjour"], conversation.Entries.Select(Describe));
    }

    /// <summary>A message typed while Claude worked, recorded as a queued_command attachment, shows as a prompt.</summary>
    [Fact]
    public async Task Shows_a_message_typed_while_Claude_worked()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Corrige le lag"),
            Reply("a1", "p1", "m1", new { type = "text", text = "Je regarde." }),
            Line(new { type = "attachment", uuid = "q1", parentUuid = "a1", isSidechain = false, timestamp = Time, attachment = new { type = "queued_command", prompt = "fini", commandMode = "prompt" } }),
            Line(new { type = "attachment", uuid = "q2", parentUuid = "q1", isSidechain = false, timestamp = Time, attachment = new { type = "queued_command", prompt = "ls", commandMode = "bash" } }),
            Reply("a2", "q2", "m2", new { type = "text", text = "Merci." }));

        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadAsync(Session);

        Assert.Equal(["Corrige le lag", "Je regarde.", "fini", "Merci."], conversation!.Entries.Select(Describe));
    }

    /// <summary>
    /// A subagent's report handed to Claude mid-turn is a queued_command attachment flagged isMeta, not a message of the
    /// user: it is left out, as the isMeta user line that carries such a report between turns is.
    /// </summary>
    [Fact]
    public async Task Leaves_out_an_agent_message_handed_over_mid_turn()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Lance la revue"),
            Reply("a1", "p1", "m1", new { type = "text", text = "Les relecteurs tournent." }),
            Line(new { type = "attachment", uuid = "q1", parentUuid = "a1", isSidechain = false, timestamp = Time, attachment = new { type = "queued_command", prompt = "<agent-message from=\"a7d6\">\nRapport</agent-message>", commandMode = "prompt", isMeta = true, origin = new { kind = "peer" } } }),
            Line(new { type = "attachment", uuid = "q2", parentUuid = "q1", isSidechain = false, timestamp = Time, attachment = new { type = "queued_command", prompt = "et ensuite ?", commandMode = "prompt", isMeta = false, origin = new { kind = "human" } } }),
            Reply("a2", "q2", "m2", new { type = "text", text = "Rapport reçu." }));

        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadAsync(Session);

        Assert.Equal(["Lance la revue", "Les relecteurs tournent.", "et ensuite ?", "Rapport reçu."], conversation!.Entries.Select(Describe));
    }

    /// <summary>
    /// A subagent's end handed to Claude mid-turn is a queued_command attachment in the task-notification mode: it
    /// gives the notice that names the agent and its status, as the user line that carries it between turns does.
    /// </summary>
    [Fact]
    public async Task Reads_an_agent_end_handed_over_mid_turn()
    {
        using TempFolder folder = new();
        const string notice = "<task-notification>\n<task-id>a859d35f16fd3dd99</task-id>\n<tool-use-id>toolu_01</tool-use-id>\n<status>completed</status>\n<summary>Agent \"Opus banc cache\" finished</summary>\n</task-notification>";
        Write(
            folder,
            Prompt("p1", null, "Lance la revue"),
            Reply("a1", "p1", "m1", new { type = "text", text = "Les relecteurs tournent." }),
            Line(new { type = "attachment", uuid = "q1", parentUuid = "a1", isSidechain = false, timestamp = Time, attachment = new { type = "queued_command", prompt = notice, commandMode = "task-notification", origin = new { kind = "task-notification", producer = "session-task" } } }),
            Reply("a2", "q1", "m2", new { type = "text", text = "Rapport reçu." }));

        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadAsync(Session);

        Notice end = Assert.Single(conversation!.Entries.OfType<Notice>());
        Assert.Equal(["a859d35f16fd3dd99"], end.AgentIds);
        Assert.Equal(AgentSignals.CompletedStatus, end.AgentStatus);
    }

    /// <summary>Read in tiny chunks, so that lines straddle them, a transcript gives the same conversation as read whole.</summary>
    [Fact]
    public async Task Reads_lines_cut_across_chunks()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Bonjour, ça va ? « oui »"),
            Reply("a1", "p1", "m1", new { type = "text", text = "Très bien.\nEt toi ?" }),
            Prompt("p2", "a1", "Une dernière question"),
            Reply("a2", "p2", "m2", new { type = "text", text = "Voilà." }));

        Conversation? whole = await new JsonlTranscriptSource(folder.Path).ReadAsync(Session);
        Conversation? chunked = await new JsonlTranscriptSource(folder.Path, new ShortReads(7)).ReadAsync(Session);

        Assert.Equal(whole!.Entries.Select(Describe), chunked!.Entries.Select(Describe));
        Assert.Equal(["Bonjour, ça va ? « oui »", "Très bien.\nEt toi ?", "Une dernière question", "Voilà."], chunked.Entries.Select(Describe));
    }

    /// <summary>A text past the cap is cut as before, escapes and accents included, without being made whole first.</summary>
    [Fact]
    public async Task Cuts_long_texts_at_the_cap()
    {
        string unit = "é\"\\\n\t☃😀a";
        string longText = string.Concat(Enumerable.Repeat(unit, (TranscriptLineParserCap / unit.Length) + 50));
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, longText), Reply("a1", "p1", "m1", new { type = "text", text = longText }));

        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadAsync(Session);

        string expected = longText[..TranscriptLineParserCap] + "…";
        Assert.Equal([expected, expected], conversation!.Entries.Select(Describe));
    }

    /// <summary>A tool result past the cap is measured whole, as the model received it, though its text is cut.</summary>
    [Fact]
    public async Task Measures_a_cut_tool_result_whole()
    {
        string unit = "é\"\\\n\t☃😀a";
        string longText = string.Concat(Enumerable.Repeat(unit, (TranscriptLineParserCap / unit.Length) + 50)) + "\n\n";
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Lis"), Reply("a1", "p1", "m1", Use("t1", "Read")), Result("r1", "a1", "t1", longText));

        ToolCall read = Assert.IsType<ToolCall>(Assert.IsType<AssistantMessage>((await ReadEntries(folder))[1]).Blocks[0]);

        Assert.True(read.Result!.Text.Length <= TranscriptLineParserCap + 1);
        Assert.Equal(ResultSize.Of(longText), read.Result.Measured);
        Assert.Equal((TranscriptLineParserCap / unit.Length) + 51, read.Result.Measured.Lines);
    }

    /// <summary>The images of a tool result are counted apart from its lines of text.</summary>
    [Fact]
    public async Task Counts_the_images_of_a_tool_result()
    {
        object[] parts = [new { type = "text", text = "une\ndeux" }, new { type = "image", source = new { type = "base64", data = "AAAA" } }];
        object[] content = [new { type = "tool_result", tool_use_id = "t1", content = parts }];
        string result = Line(new { type = "user", uuid = "r1", parentUuid = "a1", isSidechain = false, timestamp = Time, message = new { role = "user", content } });
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Regarde"), Reply("a1", "p1", "m1", Use("t1", "Read")), result);

        ToolCall read = Assert.IsType<ToolCall>(Assert.IsType<AssistantMessage>((await ReadEntries(folder))[1]).Blocks[0]);

        Assert.Equal(new ResultSize(2, 9, 1), read.Result!.Measured);
        Assert.Equal(ResultSize.Of(read.Result.Text), read.Result.Measured);
    }

    /// <summary>
    /// A session carried on in a new one, as an automatic compaction does, is followed there: before the first
    /// read from the end of its file, and when the line arrives while it is read.
    /// </summary>
    [Fact]
    public async Task Follows_a_session_continued_in_a_new_one()
    {
        SessionId next = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));
        string continued = Line(new { type = "continued-in", sessionId = Session.ToString(), continuedInSessionId = next.ToString() });
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Avant la compaction"), continued);
        folder.Write($"-home-joff-Sources/{next}.jsonl", Prompt("q1", null, "Après la compaction") + "\n");
        JsonlTranscriptSource source = new(folder.Path);

        Assert.Equal(["Après la compaction"], (await source.ReadAsync(Session))!.Entries.Select(Describe));

        using TempFolder later = new();
        string path = Write(later, Prompt("p1", null, "Avant la compaction"));
        later.Write($"-home-joff-Sources/{next}.jsonl", Prompt("q1", null, "Après la compaction") + "\n");
        JsonlTranscriptSource reading = new(later.Path);
        Assert.Equal(["Avant la compaction"], (await reading.ReadAsync(Session))!.Entries.Select(Describe));
        File.AppendAllText(path, continued + "\n");
        Assert.Equal(["Après la compaction"], (await reading.ReadAsync(Session))!.Entries.Select(Describe));
    }

    /// <summary>
    /// A session continued in one that has no transcript yet, as when the view of the agents opens one, stays shown
    /// until the new transcript is written, before the first read and while it is read.
    /// </summary>
    [Fact]
    public async Task Waits_for_the_transcript_of_the_session_continued_in()
    {
        SessionId next = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));
        string continued = Line(new { type = "continued-in", sessionId = Session.ToString(), continuedInSessionId = next.ToString() });
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Avant les agents"), continued);
        JsonlTranscriptSource source = new(folder.Path);

        Assert.Equal(["Avant les agents"], (await source.ReadAsync(Session))!.Entries.Select(Describe));
        Assert.Equal(["Avant les agents"], (await source.ReadAsync(Session))!.Entries.Select(Describe));
        folder.Write($"-home-joff-Sources/{next}.jsonl", Prompt("q1", null, "Après les agents") + "\n");
        Assert.Equal(["Après les agents"], (await source.ReadAsync(Session))!.Entries.Select(Describe));
    }

    private const int TranscriptLineParserCap = 20_000;

    // Serves at most a few bytes per read, as a remote file read in small pieces would.
    /// <summary>
    /// With snapshots, a session no longer read is written to disk and dropped; a later start restores it and
    /// reads only the bytes added since, plus the few compared, and skips the end of the transcript.
    /// </summary>
    [Fact]
    public async Task Restores_a_snapshot_and_reads_only_what_was_added()
    {
        SessionId other = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));
        using TempFolder folder = new();
        using TempFolder cache = new();
        string long_ = new('x', 60_000);
        string path = Write(folder, Prompt("p1", null, "Un " + long_), Reply("a1", "p1", "m1", Text("Réponse")), Result("r1", "a1", "t1", "Sortie"));
        folder.Write($"-home-joff-Sources/{other}.jsonl", Prompt("q1", null, "Autre") + "\n");
        JsonlTranscriptSource first = new(folder.Path, snapshots: new TranscriptSnapshots(cache.Path));
        await first.ReadAsync(Session);
        await first.ReadAsync(other);
        File.AppendAllText(path, Prompt("p2", "r1", "Deux") + "\n");

        CountingReads counting = new();
        JsonlTranscriptSource later = new(folder.Path, counting, new TranscriptSnapshots(cache.Path));
        // The end shown first is the snapshot's tail, as it was read, before the line added since.
        Assert.Equal("Réponse", Describe((await later.ReadRecentAsync(Session))!.Entries[^1]));
        Conversation restored = (await later.ReadAsync(Session))!;
        Conversation fresh = (await new JsonlTranscriptSource(folder.Path).ReadAsync(Session))!;

        Assert.Equal(fresh.Entries.Select(Describe), restored.Entries.Select(Describe));
        Assert.Equal("Deux", Describe(restored.Entries[^1]));
        // The last 4 KB twice for a continued-in line, 4 KB and 1 KB compared, and the line added.
        Assert.InRange(counting.Bytes, 1, 15_000);
    }

    /// <summary>A tool result restored from a snapshot keeps the size it was measured at before its text was cut.</summary>
    [Fact]
    public async Task Restores_the_size_of_a_cut_tool_result()
    {
        SessionId other = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));
        using TempFolder folder = new();
        using TempFolder cache = new();
        string output = string.Join("\n", Enumerable.Repeat(new string('x', 99), 1_000));
        Write(folder, Prompt("p1", null, "Lis"), Billed("a1", "p1", "m1", Use("t1", "Read"), 1_000), Result("r1", "a1", "t1", output), Billed("a2", "r1", "m2", Text("Lu"), 26_000));
        JsonlTranscriptSource first = new(folder.Path, snapshots: new TranscriptSnapshots(cache.Path));
        await first.ReadAsync(Session);
        await first.ReadAsync(other);

        Conversation restored = (await new JsonlTranscriptSource(folder.Path, snapshots: new TranscriptSnapshots(cache.Path)).ReadAsync(Session))!;

        AssistantMessage reply = Assert.IsType<AssistantMessage>(restored.Entries[1]);
        ToolCall read = Assert.IsType<ToolCall>(reply.Blocks[0]);
        Assert.Equal(new ResultSize(1_000, 100_000, 0), read.Result!.Measured);
        Assert.Equal((25_000, "{\"command\":\"ls\"}".Length), (reply.AddedTokens, read.InputLength));
    }

    /// <summary>
    /// A reply that called tools added to the context exactly what the next reply read more than it: the calls, their
    /// results and what came with them.
    /// </summary>
    [Fact]
    public async Task Reads_what_a_reply_added_to_the_context()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Cherche"),
            Billed("a1", "p1", "m1", Use("t1", "Bash"), 46_659),
            Result("r1", "a1", "t1", "trouvé"),
            Billed("a2", "r1", "m2", Use("t2", "Bash"), 47_012),
            Result("r2", "a2", "t2", "rien"));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        Assert.Equal(353, Assert.IsType<AssistantMessage>(entries[1]).AddedTokens);
        // The last reply waits for the next one to know what it added.
        Assert.Null(Assert.IsType<AssistantMessage>(entries[2]).AddedTokens);
    }

    /// <summary>
    /// What a reply added stays unknown when a prompt came before the next reply, or when the context shrank, as
    /// after a compaction, and when the transcript does not tell the context.
    /// </summary>
    [Fact]
    public async Task Leaves_unknown_what_a_reply_added_past_a_prompt_or_a_drop()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Un"),
            Billed("a1", "p1", "m1", Text("Fait"), 10_000),
            Prompt("p2", "a1", "Deux"),
            Billed("a2", "p2", "m2", Use("t2", "Bash"), 12_000),
            Result("r2", "a2", "t2", "ok"),
            Billed("a3", "r2", "m3", Use("t3", "Bash"), 3_000),
            Result("r3", "a3", "t3", "ok"),
            Reply("a4", "r3", "m4", Text("Fini")));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        Assert.All(entries.OfType<AssistantMessage>(), reply => Assert.Null(reply.AddedTokens));
    }

    /// <summary>A transcript that no longer starts with the same bytes is read again from the start.</summary>
    [Fact]
    public async Task Ignores_a_snapshot_of_a_replaced_transcript()
    {
        SessionId other = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));
        using TempFolder folder = new();
        using TempFolder cache = new();
        Write(folder, Prompt("p1", null, "Avant"), Prompt("p2", "p1", "Encore"));
        folder.Write($"-home-joff-Sources/{other}.jsonl", Prompt("q1", null, "Autre") + "\n");
        JsonlTranscriptSource first = new(folder.Path, snapshots: new TranscriptSnapshots(cache.Path));
        await first.ReadAsync(Session);
        await first.ReadAsync(other);
        Write(folder, Prompt("n1", null, "Remplacé"), Prompt("n2", "n1", "Et plus long encore"));

        JsonlTranscriptSource later = new(folder.Path, snapshots: new TranscriptSnapshots(cache.Path));

        Assert.Equal(["Remplacé", "Et plus long encore"], (await later.ReadAsync(Session))!.Entries.Select(Describe));
    }

    /// <summary>
    /// The tail keeps only the last records, and a transcript whose snapshot no longer matches shows no tail: the
    /// end would come from what the file no longer holds.
    /// </summary>
    [Fact]
    public async Task Keeps_the_last_records_in_the_tail_and_drops_it_with_its_snapshot()
    {
        SessionId other = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));
        using TempFolder folder = new();
        using TempFolder cache = new();
        int count = TranscriptSnapshots.TailRecords + 100;
        Write(folder, [.. Enumerable.Range(0, count).Select(index => Prompt($"p{index}", index == 0 ? null : $"p{index - 1}", $"{index}"))]);
        folder.Write($"-home-joff-Sources/{other}.jsonl", Prompt("q1", null, "Autre") + "\n");
        JsonlTranscriptSource first = new(folder.Path, snapshots: new TranscriptSnapshots(cache.Path));
        await first.ReadAsync(Session);
        await first.ReadAsync(other);

        Conversation tail = (await new JsonlTranscriptSource(folder.Path, snapshots: new TranscriptSnapshots(cache.Path)).ReadRecentAsync(Session))!;
        Assert.Equal(TranscriptSnapshots.TailRecords, tail.Entries.Count);
        Assert.Equal($"{count - 1}", Describe(tail.Entries[^1]));

        Assert.Single(Directory.GetFiles(cache.Path, "*.tail"));
        Write(folder, Prompt("n1", null, "Remplacé " + new string('x', 20_000)));
        await new JsonlTranscriptSource(folder.Path, snapshots: new TranscriptSnapshots(cache.Path)).ReadAsync(Session);
        Assert.Empty(Directory.GetFiles(cache.Path, "*.tail"));
    }

    /// <summary>A snapshot unused for seven days is deleted at the next start.</summary>
    [Fact]
    public async Task Deletes_snapshots_unused_for_seven_days()
    {
        SessionId other = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));
        using TempFolder folder = new();
        using TempFolder cache = new();
        Write(folder, Prompt("p1", null, "Un"));
        folder.Write($"-home-joff-Sources/{other}.jsonl", Prompt("q1", null, "Autre") + "\n");
        JsonlTranscriptSource first = new(folder.Path, snapshots: new TranscriptSnapshots(cache.Path));
        await first.ReadAsync(Session);
        await first.ReadAsync(other);
        Assert.Equal(2, Directory.GetFiles(cache.Path).Length);

        _ = new TranscriptSnapshots(cache.Path, DateTimeOffset.UtcNow.AddDays(6));
        Assert.Equal(2, Directory.GetFiles(cache.Path).Length);
        _ = new TranscriptSnapshots(cache.Path, DateTimeOffset.UtcNow.AddDays(8));
        Assert.Empty(Directory.GetFiles(cache.Path));
    }

    private sealed class CountingReads : ClaudeSessions.Adapters.Files.IFileAccess
    {
        public long Bytes { get; private set; }

        public ClaudeSessions.Adapters.Files.FileSlice? Read(string path, long offset, int maxLength)
        {
            ClaudeSessions.Adapters.Files.FileSlice? slice = ClaudeSessions.Adapters.Files.LocalFileAccess.Instance.Read(path, offset, maxLength);
            Bytes += slice?.Data.Length ?? 0;
            return slice;
        }

        public string? Find(string directory, string name) => ClaudeSessions.Adapters.Files.LocalFileAccess.Instance.Find(directory, name);

        public void Delete(string path) => ClaudeSessions.Adapters.Files.LocalFileAccess.Instance.Delete(path);
    }

    private sealed class ShortReads(int bytes) : ClaudeSessions.Adapters.Files.IFileAccess
    {
        public ClaudeSessions.Adapters.Files.FileSlice? Read(string path, long offset, int maxLength)
        {
            return ClaudeSessions.Adapters.Files.LocalFileAccess.Instance.Read(path, offset, Math.Min(maxLength, bytes));
        }

        public string? Find(string directory, string name) => ClaudeSessions.Adapters.Files.LocalFileAccess.Instance.Find(directory, name);

        public void Delete(string path) => ClaudeSessions.Adapters.Files.LocalFileAccess.Instance.Delete(path);
    }

    /// <summary>Each read takes only what was added; a line still being written waits for the next read.</summary>
    [Fact]
    public async Task Reads_only_complete_lines_added_since_the_last_read()
    {
        using TempFolder folder = new();
        string file = Write(folder, Prompt("p1", null, "Un"));
        JsonlTranscriptSource source = new(folder.Path);
        Assert.Single((await source.ReadAsync(Session))!.Entries);

        string next = Reply("a1", "p1", "m1", Text("Réponse"));
        File.AppendAllText(file, next[..10]);
        Assert.Single((await source.ReadAsync(Session))!.Entries);

        File.AppendAllText(file, next[10..] + "\n");
        Assert.Equal(2, (await source.ReadAsync(Session))!.Entries.Count);
    }

    /// <summary>A file shorter than what was read was replaced: it is read again from the start.</summary>
    [Fact]
    public async Task Starts_over_when_the_file_was_replaced()
    {
        using TempFolder folder = new();
        string file = Write(folder, Prompt("p1", null, "Un long message de départ"), Reply("a1", "p1", "m1", Text("Réponse")));
        JsonlTranscriptSource source = new(folder.Path);
        Assert.Equal(2, (await source.ReadAsync(Session))!.Entries.Count);

        File.WriteAllText(file, Prompt("q1", null, "Neuf") + "\n");

        Assert.Equal(["Neuf"], (await source.ReadAsync(Session))!.Entries.Select(Describe));
    }

    /// <summary>The file change of an Edit comes with its result, and a Write that creates a file shows its content as added lines.</summary>
    [Fact]
    public async Task Reads_the_file_change_of_edit_and_write()
    {
        using TempFolder folder = new();
        object[] edit = [new { type = "tool_result", tool_use_id = "t1", content = "updated" }];
        object[] write = [new { type = "tool_result", tool_use_id = "t2", content = "created" }];
        object[] hunks = [new { oldStart = 56, oldLines = 1, newStart = 56, newLines = 2, lines = new[] { " a", "-b", "+c", "+d" } }];
        Write(
            folder,
            Prompt("p1", null, "Change"),
            Reply("a1", "p1", "m1", Use("t1", "Edit")),
            Reply("a2", "a1", "m1", Use("t2", "Write")),
            Line(new { type = "user", uuid = "r1", parentUuid = "a2", isSidechain = false, timestamp = Time, message = new { role = "user", content = edit }, toolUseResult = new { type = "update", structuredPatch = hunks } }),
            Line(new { type = "user", uuid = "r2", parentUuid = "r1", isSidechain = false, timestamp = Time, message = new { role = "user", content = write }, toolUseResult = new { type = "create", content = "un\r\ndeux\n", structuredPatch = Array.Empty<object>() } }));

        AssistantMessage reply = Assert.IsType<AssistantMessage>((await ReadEntries(folder))[1]);

        DiffHunk change = Assert.Single(Assert.IsType<ToolCall>(reply.Blocks[0]).Result!.Patch!);
        Assert.Equal((56, 56), (change.OldStart, change.NewStart));
        Assert.Equal([" a", "-b", "+c", "+d"], change.Lines);
        DiffHunk created = Assert.Single(Assert.IsType<ToolCall>(reply.Blocks[1]).Result!.Patch!);
        Assert.Equal((0, 1), (created.OldStart, created.NewStart));
        Assert.Equal(["+un", "+deux"], created.Lines);
    }

    /// <summary>A reply carries its tokens and whether it ends the turn; the turn's duration and an interruption end a turn.</summary>
    [Fact]
    public async Task Reads_tokens_and_turn_ends()
    {
        using TempFolder folder = new();
        Write(
            folder,
            Prompt("p1", null, "Liste"),
            Line(new { type = "assistant", uuid = "a1", parentUuid = "p1", isSidechain = false, timestamp = Time, message = new { id = "m1", role = "assistant", stop_reason = "end_turn", usage = new { output_tokens = 2458 }, content = new[] { Text("Fait") } } }),
            Line(new { type = "system", subtype = "turn_duration", uuid = "s1", parentUuid = "a1", isSidechain = false, timestamp = Time, durationMs = 33991 }),
            Prompt("p2", "s1", "Encore"),
            Prompt("i1", "p2", "[Request interrupted by user]"));

        IReadOnlyList<ConversationEntry> entries = await ReadEntries(folder);

        AssistantMessage reply = Assert.IsType<AssistantMessage>(entries[1]);
        Assert.Equal((2458, true), (reply.OutputTokens, reply.EndsTurn));
        Assert.Equal(new TurnEnd(reply.Timestamp, TimeSpan.FromMilliseconds(33991), false), entries[2]);
        Assert.True(Assert.IsType<TurnEnd>(entries[4]).Interrupted);
    }

    /// <summary>The recent entries come from the end of the transcript only, and are mapped again only once it grew.</summary>
    [Fact]
    public async Task Reads_the_recent_entries_from_the_end()
    {
        using TempFolder folder = new();
        string filler = new('x', 400);
        string[] lines = [.. Enumerable.Range(0, 4000).Select(index => Prompt($"p{index}", index == 0 ? null : $"p{index - 1}", $"{index} {filler}"))];
        string path = Write(folder, lines);
        JsonlTranscriptSource source = new(folder.Path);

        Conversation? recent = await source.ReadRecentAsync(Session);

        Assert.InRange(recent!.Entries.Count, 1, JsonlTranscriptSource.RecentRecords);
        Assert.StartsWith("3999 ", Assert.IsType<UserPrompt>(recent.Entries[^1]).Text);
        Assert.Same(recent, await source.ReadRecentAsync(Session));
        File.AppendAllText(path, Prompt("p4000", "p3999", "fin") + "\n");
        Assert.Equal("fin", Assert.IsType<UserPrompt>((await source.ReadRecentAsync(Session))!.Entries[^1]).Text);
    }

    /// <summary>
    /// A message typed while Claude Code is busy, as during a /compact, waits in its queue from its enqueue until it is
    /// taken in: the conversation tells since when, and nothing once it left the queue.
    /// </summary>
    [Fact]
    public async Task Tells_since_when_a_message_waits_in_the_queue()
    {
        using TempFolder folder = new();
        string path = Write(folder, Prompt("p1", null, "Un"), Queue("enqueue", "2026-11-12T10:00:05.000Z"));
        JsonlTranscriptSource source = new(folder.Path);

        DateTimeOffset? waiting = (await source.ReadRecentAsync(Session))!.QueuedSince;
        File.AppendAllText(path, Queue("dequeue", "2026-11-12T10:00:40.000Z") + "\n" + Prompt("p2", "p1", "Deux") + "\n");
        Conversation? taken = await source.ReadRecentAsync(Session);

        Assert.Equal(new DateTimeOffset(2026, 11, 12, 10, 0, 5, TimeSpan.Zero), waiting);
        Assert.Null(taken!.QueuedSince);
        Assert.Equal("Deux", Assert.IsType<UserPrompt>(taken.Entries[^1]).Text);
    }

    /// <summary>The queue empties one message per dequeue or remove, all at once on popAll, and never goes below empty.</summary>
    [Theory]
    [InlineData(new[] { "enqueue", "enqueue", "remove" }, true)]
    [InlineData(new[] { "enqueue", "enqueue", "remove", "dequeue" }, false)]
    [InlineData(new[] { "enqueue", "enqueue", "popAll" }, false)]
    [InlineData(new[] { "dequeue", "remove", "enqueue" }, true)]
    [InlineData(new[] { "enqueue", "rename" }, true)]
    public async Task Counts_the_messages_left_in_the_queue(string[] operations, bool waits)
    {
        using TempFolder folder = new();
        Write(folder, [Prompt("p1", null, "Un"), .. operations.Select(operation => Queue(operation, Time))]);

        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadRecentAsync(Session);

        Assert.Equal(waits, conversation!.QueuedSince is not null);
    }

    /// <summary>
    /// The messages typed while Claude Code was busy are given in their order, until a dequeue takes the oldest or a
    /// remove takes the one it names.
    /// </summary>
    [Fact]
    public async Task Gives_the_messages_waiting_in_the_queue_in_order()
    {
        using TempFolder folder = new();
        string path = Write(folder, Prompt("p1", null, "Un"), Queue("enqueue", Time, "/compact"), Queue("enqueue", Time, "Et ensuite ?"), Queue("enqueue", Time, "Troisième"));
        JsonlTranscriptSource source = new(folder.Path);

        IReadOnlyList<string>? waiting = (await source.ReadRecentAsync(Session))!.Queued;
        File.AppendAllText(path, Queue("dequeue", Time, null) + "\n" + Queue("remove", Time, "Troisième") + "\n");
        IReadOnlyList<string>? left = (await source.ReadRecentAsync(Session))!.Queued;

        Assert.Equal(["/compact", "Et ensuite ?", "Troisième"], waiting);
        Assert.Equal(["Et ensuite ?"], left);
    }

    /// <summary>
    /// The notices of background agents, which Claude Code queues in its own tags, and lines without a message are
    /// not messages the user typed: the queue still waits, but shows none of them.
    /// </summary>
    [Fact]
    public async Task Leaves_out_the_notices_queued_by_claude_code()
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Un"), Queue("enqueue", Time, "<task-notification>\n<task-id>a1</task-id>"), Queue("enqueue", Time, null), Queue("enqueue", Time, "  "));

        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadRecentAsync(Session);

        Assert.NotNull(conversation!.QueuedSince);
        Assert.Empty(conversation.Queued!);
    }

    /// <summary>A queue line that is not valid JSON, or carries no operation, changes nothing and breaks no read.</summary>
    [Fact]
    public async Task Ignores_a_broken_queue_line()
    {
        using TempFolder folder = new();
        Write(folder, Prompt("p1", null, "Un"), "{\"type\":\"queue-operation\",\"operation\":", Line(new { type = "queue-operation", timestamp = Time }), Reply("a1", "p1", "m1", Text("Fait")));

        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadRecentAsync(Session);

        Assert.Null(conversation!.QueuedSince);
        Assert.Equal(2, conversation.Entries.Count);
    }

    // category N/A: malicious — the transcript is written by Claude Code on this machine; a broken line is the fringe case above.

    /// <summary>A session without a transcript has no conversation.</summary>
    [Fact]
    public async Task Reads_nothing_without_a_transcript()
    {
        using TempFolder folder = new();

        Assert.Null(await new JsonlTranscriptSource(folder.Path).ReadAsync(Session));
        Assert.Null(await new JsonlTranscriptSource(Path.Combine(folder.Path, "missing")).ReadAsync(Session));
    }

    private static async Task<IReadOnlyList<ConversationEntry>> ReadEntries(TempFolder folder)
    {
        Conversation? conversation = await new JsonlTranscriptSource(folder.Path).ReadAsync(Session);
        Assert.NotNull(conversation);
        return conversation.Entries;
    }

    private static string Describe(ConversationEntry entry)
    {
        return entry switch
        {
            UserPrompt prompt => prompt.Text,
            AssistantMessage reply => string.Join(" ", reply.Blocks.OfType<AssistantText>().Select(t => t.Text)),
            CompactionMarker => "[compaction]",
            _ => entry.GetType().Name,
        };
    }

    private static string Write(TempFolder folder, params string[] lines)
    {
        return folder.Write($"-home-joff-Sources/{Session}.jsonl", string.Join("\n", lines) + "\n");
    }

    private static string Line(object record)
    {
        return JsonSerializer.Serialize(record);
    }

    private static string Queue(string operation, string timestamp, string? content = "message")
    {
        return content is null
            ? Line(new { type = "queue-operation", operation, timestamp, sessionId = Session.ToString() })
            : Line(new { type = "queue-operation", operation, timestamp, sessionId = Session.ToString(), content });
    }

    private static string Prompt(string uuid, string? parent, string text, bool meta = false)
    {
        return Line(new { type = "user", uuid, parentUuid = parent, isSidechain = false, isMeta = meta, timestamp = Time, message = new { role = "user", content = text } });
    }

    private static string Reply(string uuid, string parent, string messageId, object block, bool sidechain = false)
    {
        return Line(new { type = "assistant", uuid, parentUuid = parent, isSidechain = sidechain, timestamp = Time, message = new { id = messageId, role = "assistant", content = new[] { block } } });
    }

    // A reply that tells the context it read: two tokens sent fresh, the rest split between the cache's write and read.
    private static string Billed(string uuid, string parent, string messageId, object block, int context)
    {
        var usage = new { input_tokens = 2, cache_creation_input_tokens = 100, cache_read_input_tokens = context - 102, output_tokens = 50 };
        return Line(new { type = "assistant", uuid, parentUuid = parent, isSidechain = false, timestamp = Time, message = new { id = messageId, role = "assistant", usage, content = new[] { block } } });
    }

    private static string Result(string uuid, string parent, string toolUseId, string text, bool error = false)
    {
        object[] content = [new { type = "tool_result", tool_use_id = toolUseId, content = text, is_error = error }];
        return Line(new { type = "user", uuid, parentUuid = parent, isSidechain = false, timestamp = Time, message = new { role = "user", content } });
    }

    private static string Boundary(string uuid, string logicalParent)
    {
        return Line(new { type = "system", subtype = "compact_boundary", uuid, parentUuid = (string?)null, logicalParentUuid = logicalParent, isSidechain = false, timestamp = Time, content = "Conversation compacted" });
    }

    private static object Text(string text)
    {
        return new { type = "text", text };
    }

    private static object Thinking(string thinking)
    {
        return new { type = "thinking", thinking };
    }

    private static object Use(string id, string name)
    {
        return new { type = "tool_use", id, name, input = new { command = "ls" } };
    }
}
