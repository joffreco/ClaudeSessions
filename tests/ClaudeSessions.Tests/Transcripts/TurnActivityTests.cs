using System;
using System.Collections.Generic;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>Telling from a conversation whether Claude is working.</summary>
public sealed class TurnActivityTests
{
    private static readonly SessionId Session = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));
    private static readonly DateTimeOffset Sent = new(2026, 11, 14, 10, 0, 0, TimeSpan.Zero);

    /// <summary>After a prompt, the turn runs: its start, the tokens of its replies and the tool awaited are given.</summary>
    [Fact]
    public void A_turn_runs_from_the_prompt()
    {
        Conversation conversation = Of(
            new UserPrompt(Sent, "Liste"),
            new AssistantMessage(Sent.AddSeconds(2), [new ToolCall("t1", "Read", "{}", new ToolResult("ok", false))], 120),
            new AssistantMessage(Sent.AddSeconds(5), [new AssistantText("Je lance"), new ToolCall("t2", "Bash", "{}", null)], 380));

        TurnProgress? progress = TurnActivity.Of(conversation, Sent.AddSeconds(33));

        Assert.Equal(new TurnProgress(Sent, 500, "Bash"), progress);
    }

    /// <summary>The end Claude Code marks, an interruption or a reply that ends the turn stops it.</summary>
    [Fact]
    public void A_turn_stops_at_its_end()
    {
        UserPrompt prompt = new(Sent, "Liste");
        AssistantMessage answer = new(Sent.AddSeconds(4), [new AssistantText("Fait")], 50);

        Assert.Null(TurnActivity.Of(Of(prompt, answer, new TurnEnd(Sent.AddSeconds(5), TimeSpan.FromSeconds(5), false)), Sent.AddSeconds(6)));
        Assert.Null(TurnActivity.Of(Of(prompt, new TurnEnd(Sent.AddSeconds(1), null, true)), Sent.AddSeconds(6)));
        Assert.Null(TurnActivity.Of(Of(prompt, answer with { EndsTurn = true }), Sent.AddSeconds(6)));
        Assert.NotNull(TurnActivity.Of(Of(prompt, answer), Sent.AddSeconds(6)));
    }

    /// <summary>Without a prompt, or long silent with no tool awaited, nothing runs; a tool awaited keeps the turn going.</summary>
    [Fact]
    public void Nothing_runs_without_a_prompt_or_after_a_long_silence()
    {
        Assert.Null(TurnActivity.Of(null, Sent));
        Assert.Null(TurnActivity.Of(Of(new AssistantMessage(Sent, [new AssistantText("Bonjour")])), Sent));

        DateTimeOffset later = Sent + TurnActivity.StaleAfter + TimeSpan.FromSeconds(1);
        Conversation silent = Of(new UserPrompt(Sent, "Liste")) with { LastWrite = Sent };
        Assert.Null(TurnActivity.Of(silent, later));
        Conversation waiting = Of(new UserPrompt(Sent, "Liste"), new AssistantMessage(Sent, [new ToolCall("t1", "Bash", "{}", null)])) with { LastWrite = Sent };
        Assert.Equal("Bash", TurnActivity.Of(waiting, later)?.RunningTool);
    }

    /// <summary>A question of Claude or a plan to approve, not answered yet, waits for the user; another tool does not.</summary>
    [Theory]
    [InlineData("AskUserQuestion", true)]
    [InlineData("ExitPlanMode", true)]
    [InlineData("Bash", false)]
    public void A_question_waits_for_the_user(string tool, bool awaits)
    {
        Conversation conversation = Of(new UserPrompt(Sent, "Liste"), new AssistantMessage(Sent.AddSeconds(2), [new ToolCall("t1", tool, "{}", null)]));

        Assert.Equal(awaits, TurnActivity.Of(conversation, Sent.AddSeconds(30))?.AwaitsAnswer);
    }

    /// <summary>Once answered, the question no longer waits.</summary>
    [Fact]
    public void An_answered_question_no_longer_waits()
    {
        Conversation conversation = Of(
            new UserPrompt(Sent, "Liste"),
            new AssistantMessage(Sent.AddSeconds(2), [new ToolCall("t1", "AskUserQuestion", "{}", new ToolResult("Tableau compact", false))]));

        Assert.False(TurnActivity.Of(conversation, Sent.AddSeconds(30))?.AwaitsAnswer);
    }

    /// <summary>
    /// A background agent's notice starts a turn with no prompt in the transcript: the replies after the last end run
    /// as a turn, from the first of them, and a question they ask waits for the user.
    /// </summary>
    [Fact]
    public void A_turn_resumed_by_a_background_notice_runs_from_its_first_reply()
    {
        Conversation conversation = Of(
            new UserPrompt(Sent, "Liste"),
            new AssistantMessage(Sent.AddSeconds(4), [new AssistantText("Lancé")], 50),
            new TurnEnd(Sent.AddSeconds(5), TimeSpan.FromSeconds(5), false),
            new AssistantMessage(Sent.AddMinutes(20), [new ToolCall("t1", "Bash", "{}", new ToolResult("ok", false))], 70),
            new AssistantMessage(Sent.AddMinutes(21), [new ToolCall("t2", "AskUserQuestion", "{}", null)], 30));

        TurnProgress? progress = TurnActivity.Of(conversation, Sent.AddMinutes(22));

        Assert.Equal(new TurnProgress(Sent.AddMinutes(20), 100, "AskUserQuestion"), progress);
        Assert.True(progress?.AwaitsAnswer);
    }

    /// <summary>A resumed turn stops at its own end, as a prompted one does.</summary>
    [Fact]
    public void A_resumed_turn_stops_at_its_own_end()
    {
        Conversation conversation = Of(
            new UserPrompt(Sent, "Liste"),
            new TurnEnd(Sent.AddSeconds(5), TimeSpan.FromSeconds(5), false),
            new AssistantMessage(Sent.AddMinutes(20), [new AssistantText("Rapport reçu")], 70),
            new TurnEnd(Sent.AddMinutes(21), TimeSpan.FromMinutes(1), false));

        Assert.Null(TurnActivity.Of(conversation, Sent.AddMinutes(22)));
    }

    /// <summary>After an end, a notice with no reply from Claude starts no turn.</summary>
    [Fact]
    public void A_notice_alone_after_an_end_starts_no_turn()
    {
        Conversation conversation = Of(
            new UserPrompt(Sent, "Liste"),
            new TurnEnd(Sent.AddSeconds(5), TimeSpan.FromSeconds(5), false),
            new Notice(Sent.AddMinutes(20), "Compacté"));

        Assert.Null(TurnActivity.Of(conversation, Sent.AddMinutes(20)));
    }

    /// <summary>A resumed turn long silent with no tool awaited is taken as over, as a prompted one is.</summary>
    [Fact]
    public void A_silent_resumed_turn_with_no_tool_awaited_is_over()
    {
        Conversation conversation = Of(
            new UserPrompt(Sent, "Liste"),
            new TurnEnd(Sent.AddSeconds(5), TimeSpan.FromSeconds(5), false),
            new AssistantMessage(Sent.AddMinutes(20), [new AssistantText("Je regarde")], 70)) with
        { LastWrite = Sent.AddMinutes(20) };

        Assert.Null(TurnActivity.Of(conversation, Sent.AddMinutes(20) + TurnActivity.StaleAfter + TimeSpan.FromSeconds(1)));
    }

    /// <summary>A message waiting in Claude Code's queue is held, until the queue has been left untouched too long.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void A_queued_message_is_held_until_the_queue_goes_stale(int secondsPastStale, bool held)
    {
        Conversation queued = Of(new UserPrompt(Sent, "Liste")) with { QueuedSince = Sent.AddMinutes(1) };
        DateTimeOffset now = Sent.AddMinutes(1) + TurnActivity.StaleAfter + TimeSpan.FromSeconds(secondsPastStale);

        bool holds = TurnActivity.HoldsQueuedMessage(queued, now);

        Assert.Equal(held, holds);
    }

    /// <summary>Without a queued message, or without a conversation, nothing is held.</summary>
    [Fact]
    public void Nothing_is_held_without_a_queued_message()
    {
        Conversation idle = Of(new UserPrompt(Sent, "Liste"));

        bool holds = TurnActivity.HoldsQueuedMessage(idle, Sent) || TurnActivity.HoldsQueuedMessage(null, Sent);

        Assert.False(holds);
    }

    /// <summary>
    /// The queued messages show while the queue is fresh, and past that while a turn still runs; a stale queue with no
    /// turn under way, left by a session that died, shows nothing.
    /// </summary>
    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(true, 30, true)]
    [InlineData(false, 30, false)]
    public void Queued_messages_show_while_the_queue_is_fresh_or_a_turn_runs(bool turnRuns, int minutesLater, bool shown)
    {
        ConversationEntry last = turnRuns
            ? new AssistantMessage(Sent, [new ToolCall("t1", "Bash", "{}", null)], 10)
            : new AssistantMessage(Sent, [new AssistantText("Fait")], 10, EndsTurn: true);
        Conversation conversation = Of(new UserPrompt(Sent, "Liste"), last) with { LastWrite = Sent, QueuedSince = Sent, Queued = ["/compact"] };

        IReadOnlyList<string> queued = TurnActivity.QueuedMessages(conversation, Sent.AddMinutes(minutesLater));

        Assert.Equal(shown ? ["/compact"] : [], queued);
    }

    /// <summary>Without a conversation, or with an empty queue, no message shows.</summary>
    [Fact]
    public void No_queued_message_shows_without_a_queue()
    {
        Conversation idle = Of(new UserPrompt(Sent, "Liste")) with { QueuedSince = Sent };

        bool any = TurnActivity.QueuedMessages(idle, Sent).Count > 0 || TurnActivity.QueuedMessages(null, Sent).Count > 0;

        Assert.False(any);
    }

    private static Conversation Of(params ConversationEntry[] entries)
    {
        return new Conversation(Session, entries, []);
    }
}
