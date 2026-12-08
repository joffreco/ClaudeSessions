using System;
using System.Collections.Generic;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Core.Domain;

/// <summary>What Conversations shows of a session after a rewind, until its transcript moves on.</summary>
public sealed class RewindCutsTests
{
    private static readonly TabId Tab = new(Guid.Parse("cccccccc-0000-0000-0000-000000000001"));
    private static readonly SessionId Session = new(Guid.Parse("dddddddd-0000-0000-0000-000000000001"));
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 18, 0, 0, TimeSpan.Zero);

    private readonly RewindCuts _cuts = new();

    /// <summary>The user's messages are found with their positions among the entries.</summary>
    [Fact]
    public void Finds_the_messages_to_go_back_to()
    {
        List<ConversationEntry> entries = Conversation();

        IReadOnlyList<(int Entry, UserPrompt Prompt)> prompts = RewindCuts.PromptsOf(entries);

        Assert.Equal([0, 2], [prompts[0].Entry, prompts[1].Entry]);
        Assert.Equal("deux", prompts[1].Prompt.Text);
    }

    /// <summary>After a rewind, the view stops before the message gone back to while the transcript is unchanged.</summary>
    [Fact]
    public void Cuts_the_view_while_the_transcript_is_unchanged()
    {
        List<ConversationEntry> entries = Conversation();
        _cuts.Record(Tab, Session, 2, entries);

        IReadOnlyList<ConversationEntry> shown = _cuts.Apply(Tab, Session, entries);

        Assert.Equal(2, shown.Count);
        Assert.True(_cuts.Holds(Tab));
    }

    /// <summary>A new entry in the transcript, the next message, ends the cut.</summary>
    [Fact]
    public void Forgets_the_cut_once_the_transcript_moves_on()
    {
        List<ConversationEntry> entries = [.. Conversation()];
        _cuts.Record(Tab, Session, 2, entries);
        entries.Add(new UserPrompt(Start.AddMinutes(9), "trois"));

        IReadOnlyList<ConversationEntry> shown = _cuts.Apply(Tab, Session, entries);

        Assert.Equal(entries.Count, shown.Count);
        Assert.False(_cuts.Holds(Tab));
    }

    /// <summary>Another session in the tab, after /clear for instance, ends the cut.</summary>
    [Fact]
    public void Forgets_the_cut_for_another_session()
    {
        List<ConversationEntry> entries = Conversation();
        _cuts.Record(Tab, Session, 2, entries);

        IReadOnlyList<ConversationEntry> shown = _cuts.Apply(Tab, new SessionId(Guid.NewGuid()), entries);

        Assert.Equal(entries.Count, shown.Count);
        Assert.False(_cuts.Holds(Tab));
    }

    private static List<ConversationEntry> Conversation()
    {
        return
        [
            new UserPrompt(Start, "un"),
            new TurnEnd(Start.AddMinutes(1), TimeSpan.FromMinutes(1), false),
            new UserPrompt(Start.AddMinutes(2), "deux"),
            new TurnEnd(Start.AddMinutes(3), TimeSpan.FromMinutes(1), false),
        ];
    }
}
