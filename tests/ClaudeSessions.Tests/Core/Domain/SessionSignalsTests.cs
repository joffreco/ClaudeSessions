using System;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Core.Domain;

/// <summary>What the sessions signal through their titles and the hook.</summary>
// category N/A §13.4 (malicious): titles are parsed by SessionTitle (tested in SessionTitleTests); nothing here crosses a trust boundary.
public sealed class SessionSignalsTests
{
    private static readonly SessionTitle Working = SessionTitle.Parse("◐ Fix the hook");
    private static readonly SessionTitle Idle = SessionTitle.Parse("✳ Fix the hook");
    private static readonly SessionTitle Plain = SessionTitle.Parse("Fix the hook");
    private static readonly DateTimeOffset Later = TestData.Now + TimeSpan.FromMinutes(1);

    /// <summary>A session whose last title carries the idle mark waits for the user.</summary>
    [Fact]
    public void A_session_with_the_idle_mark_waits_for_the_user()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;

        signals.OnTitle(tab, Idle, TestData.Now, DateTimeOffset.MinValue, false);

        Assert.True(signals.WaitsForUser(tab));
        Assert.False(signals.IsWorking(tab));
    }

    /// <summary>A session whose last title carries a spinner works.</summary>
    [Fact]
    public void A_session_with_a_spinner_works()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;

        signals.OnTitle(tab, Working, TestData.Now, DateTimeOffset.MinValue, false);

        Assert.True(signals.IsWorking(tab));
        Assert.False(signals.WaitsForUser(tab));
    }

    /// <summary>A title without a mark says neither that the session waits nor that it works.</summary>
    [Fact]
    public void A_title_without_a_mark_says_neither()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;

        signals.OnTitle(tab, Plain, TestData.Now, DateTimeOffset.MinValue, false);

        Assert.False(signals.WaitsForUser(tab));
        Assert.False(signals.IsWorking(tab));
    }

    /// <summary>A tab whose session never gave a title neither waits nor works.</summary>
    [Fact]
    public void A_tab_without_a_title_neither_waits_nor_works()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;

        Assert.Null(signals.StatusOf(tab));
        Assert.False(signals.WaitsForUser(tab));
        Assert.False(signals.IsWorking(tab));
    }

    /// <summary>A session that finishes working unwatched asks for a badge and waits to be looked at.</summary>
    [Fact]
    public void A_turn_finished_unwatched_asks_for_attention()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;
        signals.OnTitle(tab, Working, TestData.Now, DateTimeOffset.MinValue, false);

        bool badge = signals.OnTitle(tab, Idle, Later, DateTimeOffset.MinValue, false);

        Assert.True(badge);
        Assert.True(signals.IsWaiting(tab));
    }

    /// <summary>Forgetting the session of a sleeping tab drops its title and turns, but its tab still waits to be looked at.</summary>
    [Fact]
    public void Forgetting_the_session_keeps_the_attention_of_its_tab()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;
        signals.OnTitle(tab, Working, TestData.Now, DateTimeOffset.MinValue, false);
        signals.OnTitle(tab, Idle, Later, DateTimeOffset.MinValue, false);

        signals.ForgetSession(tab);

        Assert.Null(signals.StatusOf(tab));
        Assert.False(signals.AllowsEnding(tab, DateTimeOffset.MinValue));
        Assert.True(signals.IsWaiting(tab));
    }

    /// <summary>Forgetting a tab drops its attention too.</summary>
    [Fact]
    public void Forgetting_a_tab_drops_its_attention()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;
        signals.OnApprovalRequested(tab, TestData.Now, false);

        signals.Forget(tab);

        Assert.False(signals.AsksApproval(tab));
        Assert.Equal(TabAttention.None, signals.AttentionOf(tab));
    }

    /// <summary>A pending approval forbids ending the session, even once it waits.</summary>
    [Fact]
    public void A_pending_approval_forbids_ending_the_session()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;
        signals.OnTitle(tab, Idle, TestData.Now, DateTimeOffset.MinValue, false);

        signals.OnApprovalRequested(tab, Later, false);

        Assert.False(signals.AllowsEnding(tab, DateTimeOffset.MinValue));
    }

    /// <summary>A waiting session with nothing typed since its launch can end.</summary>
    [Fact]
    public void A_waiting_session_with_nothing_typed_can_end()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;

        signals.OnTitle(tab, Idle, TestData.Now, DateTimeOffset.MinValue, false);

        Assert.True(signals.AllowsEnding(tab, DateTimeOffset.MinValue));
    }

    /// <summary>Looking at a tab that waited ends its wait.</summary>
    [Fact]
    public void Looking_at_a_waiting_tab_ends_its_wait()
    {
        SessionSignals signals = new();
        TabId tab = TestData.Tab().Id;
        signals.OnTitle(tab, Working, TestData.Now, DateTimeOffset.MinValue, false);
        signals.OnTitle(tab, Idle, Later, DateTimeOffset.MinValue, false);

        bool waited = signals.Seen(tab);

        Assert.True(waited);
        Assert.False(signals.IsWaiting(tab));
    }
}
