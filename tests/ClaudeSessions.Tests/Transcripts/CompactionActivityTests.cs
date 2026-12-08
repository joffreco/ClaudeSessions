using System;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>Telling whether a compaction the hook signalled is still under way.</summary>
public sealed class CompactionActivityTests
{
    private static readonly SessionId Session = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));
    private static readonly DateTimeOffset Started = new(2026, 12, 8, 19, 0, 0, TimeSpan.Zero);
    private static readonly CompactionSignal Signal = new(Started, false);

    /// <summary>A fresh signal with nothing written since it counts, the conversation before it included.</summary>
    [Fact]
    public void A_compaction_runs_until_something_is_written()
    {
        Conversation before = Of(new UserPrompt(Started.AddMinutes(-2), "Bonjour"), new SlashCommand(Started.AddSeconds(-1), "/compact", ""));

        bool underWay = CompactionActivity.IsUnderWay(Signal, before, Started.AddSeconds(40));

        Assert.True(underWay);
    }

    /// <summary>Without a conversation to read, a fresh signal counts.</summary>
    [Fact]
    public void A_compaction_runs_when_the_conversation_is_unknown()
    {
        bool underWay = CompactionActivity.IsUnderWay(Signal, null, Started.AddSeconds(40));

        Assert.True(underWay);
    }

    /// <summary>An entry written at the very instant of the start is not after it.</summary>
    [Fact]
    public void An_entry_at_the_start_does_not_end_it()
    {
        Conversation atStart = Of(new CompactionMarker(Started));

        bool underWay = CompactionActivity.IsUnderWay(Signal, atStart, Started.AddSeconds(40));

        Assert.True(underWay);
    }

    /// <summary>The compaction marker, a reply or any entry written after the start ends it, even when the hook left its signal.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(55)]
    public void An_entry_after_the_start_ends_it(int secondsAfter)
    {
        Conversation after = Of(new UserPrompt(Started.AddMinutes(-2), "Bonjour"), new CompactionMarker(Started.AddSeconds(secondsAfter)));

        Assert.False(CompactionActivity.IsUnderWay(Signal, after, Started.AddSeconds(60)));
    }

    /// <summary>An entry without a time says nothing of when it was written: it does not end the compaction.</summary>
    [Fact]
    public void An_entry_without_a_time_does_not_end_it()
    {
        Conversation undated = Of(new Notice(null, "Rappel"));

        Assert.True(CompactionActivity.IsUnderWay(Signal, undated, Started.AddSeconds(30)));
    }

    /// <summary>A signal counts up to just under five minutes.</summary>
    [Fact]
    public void A_signal_counts_just_under_its_age()
    {
        Assert.True(CompactionActivity.IsUnderWay(Signal, null, Started + CompactionActivity.MaxAge - TimeSpan.FromSeconds(1)));
    }

    /// <summary>A signal left by a compaction that never ended stops counting after five minutes.</summary>
    [Theory]
    [InlineData(5 * 60)]
    [InlineData(3 * 3600)]
    public void A_signal_stops_counting_after_its_age(int secondsAfter)
    {
        Assert.False(CompactionActivity.IsUnderWay(Signal, null, Started.AddSeconds(secondsAfter)));
    }

    /// <summary>Without a signal, nothing compacts.</summary>
    [Fact]
    public void Nothing_compacts_without_a_signal()
    {
        Assert.False(CompactionActivity.IsUnderWay(null, null, Started));
    }

    /// <summary>The time shown counts from the start.</summary>
    [Fact]
    public void The_elapsed_time_counts_from_the_start()
    {
        Assert.Equal(TimeSpan.FromSeconds(33), CompactionActivity.Elapsed(Signal, Started.AddSeconds(33)));
    }

    /// <summary>It is never below zero when the reader's clock lags behind WSL's.</summary>
    [Fact]
    public void The_elapsed_time_is_never_negative()
    {
        Assert.Equal(TimeSpan.Zero, CompactionActivity.Elapsed(Signal, Started.AddSeconds(-4)));
    }

    private static Conversation Of(params ConversationEntry[] entries)
    {
        return new Conversation(Session, entries, []);
    }
}
