using System;
using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>Where each subagent stands, from the latest of its signals and of its own records, as seen on disk.</summary>
public sealed class AgentRunsTests
{
    private const string Id = "a1b1a5cb5986f668e";
    private static readonly SessionId Session = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    /// <summary>A background launch is running though its call has its result at once: the result only says it was launched.</summary>
    [Fact]
    public void A_background_launch_runs_despite_its_immediate_result()
    {
        Conversation main = MainOf(Launch(T0, background: true));

        AgentRun run = Run(main, Own(T0.AddSeconds(30)), now: T0.AddMinutes(1));

        Assert.Equal(AgentRunState.Running, run.State);
    }

    /// <summary>
    /// Each sign of completion makes it done, though Claude Code writes the agent's last record, its meta and its
    /// report within tens of milliseconds of its notice, in no fixed order.
    /// </summary>
    [Theory]
    [InlineData("notice", 66)]
    [InlineData("handback", 16)]
    [InlineData("meta", 24)]
    [InlineData("foreground", 0)]
    public void Each_sign_of_completion_makes_it_done(string sign, int recordLaterMs)
    {
        DateTimeOffset end = T0.AddMinutes(3);
        Conversation main = sign switch
        {
            "notice" => MainOf(Launch(T0, background: true), End(end, "completed")),
            "handback" => MainOf(Launch(T0, background: true), new AgentMessage(end, "", "Fait.", Id)),
            "foreground" => MainOf(Launch(T0, background: false)),
            _ => MainOf(Launch(T0, background: true)),
        };
        AgentMeta? meta = sign == "meta" ? Meta(end, finished: true) : null;

        AgentRun run = AgentRuns.Run(main, Id, meta, Own(end.AddMilliseconds(recordLaterMs)), true, end.AddMinutes(1));

        Assert.Equal(AgentRunState.Done, run.State);
    }

    /// <summary>A killed notice, or the user's stop in its meta, stops it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_kill_or_the_users_stop_stops_it(bool byMeta)
    {
        DateTimeOffset end = T0.AddMinutes(2);
        Conversation main = byMeta ? MainOf(Launch(T0, background: true)) : MainOf(Launch(T0, background: true), End(end, "killed"));

        AgentRun run = AgentRuns.Run(main, Id, byMeta ? Meta(end, stoppedByUser: true) : null, Own(end), true, end.AddSeconds(5));

        Assert.Equal(AgentRunState.Stopped, run.State);
    }

    /// <summary>No end is final: killed or stopped, then completed, is done; completed, then a spurious stopped with no record since, is still done.</summary>
    [Theory]
    [InlineData("killed", "completed", AgentRunState.Done)]
    [InlineData("stopped", "completed", AgentRunState.Done)]
    [InlineData("completed", "stopped", AgentRunState.Done)]
    [InlineData("completed", "killed", AgentRunState.Stopped)]
    public void The_latest_end_counts(string first, string then, AgentRunState expected)
    {
        Conversation main = MainOf(Launch(T0, background: true), End(T0.AddMinutes(1), first), End(T0.AddMinutes(2), then));

        AgentRun run = Run(main, Own(T0.AddMinutes(1)), now: T0.AddMinutes(3));

        Assert.Equal(expected, run.State);
    }

    /// <summary>A record of its own after an end tells it runs again: resumed after a kill, or after a silence taken as a stop.</summary>
    [Fact]
    public void A_record_after_an_end_runs_again()
    {
        Conversation killed = MainOf(Launch(T0, background: true), End(T0.AddMinutes(1), "killed"));

        AgentRun resumed = Run(killed, Own(T0.AddMinutes(5)), now: T0.AddMinutes(6));
        AgentRun silent = Run(MainOf(Launch(T0, background: true)), Own(T0.AddMinutes(1)), now: T0.AddMinutes(30));
        AgentRun spoke = Run(MainOf(Launch(T0, background: true)), Own(T0.AddMinutes(29)), now: T0.AddMinutes(30));

        Assert.Equal((AgentRunState.Running, AgentRunState.Stopped, AgentRunState.Running), (resumed.State, silent.State, spoke.State));
    }

    /// <summary>A message sent to an agent that completed runs it again, until it completes again.</summary>
    [Fact]
    public void A_message_runs_a_done_agent_again()
    {
        List<ConversationEntry> entries = [Launch(T0, background: true), End(T0.AddMinutes(1), "completed"), Message(T0.AddMinutes(40))];

        AgentRun messaged = Run(MainOf([.. entries]), Own(T0.AddMinutes(1)), now: T0.AddMinutes(41));
        entries.Add(End(T0.AddMinutes(50), "completed"));
        AgentRun again = Run(MainOf([.. entries]), Own(T0.AddMinutes(50)), now: T0.AddMinutes(51));

        Assert.Equal((AgentRunState.Running, AgentRunState.Done), (messaged.State, again.State));
    }

    /// <summary>
    /// An agent silent past the staleness delay while it awaits a tool runs on while its session runs, and is taken as
    /// stopped once the session no longer does.
    /// </summary>
    [Theory]
    [InlineData(true, AgentRunState.Running)]
    [InlineData(false, AgentRunState.Stopped)]
    public void A_long_tool_keeps_it_running_while_its_session_runs(bool sessionAlive, AgentRunState expected)
    {
        Conversation own = Conversation(new UserPrompt(T0, "Teste"), new AssistantMessage(T0.AddSeconds(5), [new ToolCall("t1", "Bash", "{}", null)], 40));

        AgentRun run = AgentRuns.Run(MainOf(Launch(T0, background: true)), Id, null, own, sessionAlive, T0.AddMinutes(30));

        Assert.Equal(expected, run.State);
    }

    /// <summary>
    /// A background agent still running after later turns is listed; a done one only when it belongs to the last turn;
    /// one launched before the part read but named by a notice is listed.
    /// </summary>
    [Fact]
    public void Lists_the_running_agents_and_the_last_turns()
    {
        const string old = "ab1a2ea5d3fe648e9";
        const string named = "a3e7200178f08c602";
        Conversation main = MainOf(
            Launch(T0, background: true),
            Launch(T0.AddSeconds(1), background: true, old),
            End(T0.AddMinutes(1), "completed", old),
            new UserPrompt(T0.AddMinutes(2), "Et ensuite ?"),
            new UserPrompt(T0.AddMinutes(3), "Encore"),
            End(T0.AddMinutes(4), "completed", named));
        Dictionary<string, Conversation> own = new() { [Id] = Own(T0.AddMinutes(4)), [old] = Own(T0.AddMinutes(1)), [named] = Own(T0.AddMinutes(4)) };

        IReadOnlyList<AgentRun> runs = AgentRuns.Of(main, new Dictionary<string, AgentMeta>(), id => own.GetValueOrDefault(id), true, T0.AddMinutes(5));

        Assert.Equal([(Id, AgentRunState.Running), (named, AgentRunState.Done)], runs.Select(run => (run.AgentId, run.State)));
    }

    /// <summary>
    /// Its time runs to now while it runs and stops at its last record once done; its tokens are its replies'; an agent
    /// named without its launch starts at its first record.
    /// </summary>
    [Fact]
    public void Times_and_counts_an_agent()
    {
        Conversation own = Conversation(new UserPrompt(T0.AddSeconds(2), "Relis"), new AssistantMessage(T0.AddMinutes(2), [new AssistantText("Fait")], 700));

        AgentRun done = AgentRuns.Run(MainOf(Launch(T0, background: true), End(T0.AddMinutes(2), "completed")), Id, Meta(T0.AddMinutes(2), finished: true, description: "Revue A"), own, true, T0.AddHours(1));
        AgentRun named = AgentRuns.Run(MainOf(Message(T0.AddMinutes(1))), Id, null, own, true, T0.AddMinutes(3));

        Assert.Equal((TimeSpan.FromMinutes(2), 700, "Revue A"), (done.Elapsed, done.OutputTokens, done.Description));
        Assert.Equal((T0.AddSeconds(2), AgentRunState.Running), (named.StartedAt, named.State));
    }

    /// <summary>Without any of its records, signals or meta, an agent launched long ago is taken as stopped, its time unknown.</summary>
    [Fact]
    public void An_agent_never_read_is_judged_from_its_launch()
    {
        AgentRun run = AgentRuns.Run(MainOf(Launch(T0, background: true)), Id, null, null, false, T0.AddHours(2));

        Assert.Equal((AgentRunState.Stopped, (TimeSpan?)null), (run.State, run.Elapsed));
    }

    // category N/A: malicious — ids reach this rule only after AgentIds.IsAgentId; the path refusal is tested in AgentTranscriptTests.

    private static AgentRun Run(Conversation main, Conversation own, DateTimeOffset now)
    {
        return AgentRuns.Run(main, Id, null, own, true, now);
    }

    private static AssistantMessage Launch(DateTimeOffset at, bool background, string id = Id)
    {
        return new AssistantMessage(at, [new ToolCall("t-" + id, "Agent", "{}", new ToolResult("Lancé", false), id, background)], 10);
    }

    private static AssistantMessage Message(DateTimeOffset at)
    {
        return new AssistantMessage(at, [new ToolCall("m-" + at.Ticks, "SendMessage", "{}", new ToolResult("Envoyé", false), MessagedAgentId: Id)], 10);
    }

    private static Notice End(DateTimeOffset at, string status, string id = Id)
    {
        return new Notice(at, status, [id], status);
    }

    private static AgentMeta Meta(DateTimeOffset writtenAt, bool finished = false, bool stoppedByUser = false, string description = "")
    {
        return new AgentMeta("general-purpose", description, null, finished, stoppedByUser, writtenAt);
    }

    // An agent's own conversation whose last record is at a given time.
    private static Conversation Own(DateTimeOffset last)
    {
        return Conversation(new UserPrompt(T0, "Fais-le"), new AssistantMessage(last, [new AssistantText("…")], 50));
    }

    private static Conversation MainOf(params ConversationEntry[] entries)
    {
        return Conversation([new UserPrompt(T0.AddSeconds(-1), "Lance l'agent"), .. entries]);
    }

    private static Conversation Conversation(params ConversationEntry[] entries)
    {
        return new Conversation(Session, entries, []);
    }
}
