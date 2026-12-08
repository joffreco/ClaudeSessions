using System;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Core.Domain;

/// <summary>Dating the turns and questions of a session to tell when ending it loses nothing.</summary>
// category N/A §13.4 (malicious): titles and times come from the tab's own session and the app's clock; no trust boundary is crossed.
public sealed class TurnTrackerTests
{
    private static readonly SessionTitle Working = SessionTitle.Parse("◐ Fix the hook");
    private static readonly SessionTitle Idle = SessionTitle.Parse("✳ Fix the hook");
    private static readonly SessionTitle Plain = SessionTitle.Parse("Fix the hook");
    private static readonly DateTimeOffset Never = DateTimeOffset.MinValue;

    private readonly TurnTracker _tracker = new();
    private readonly TabId _tab = new(Guid.NewGuid());

    /// <summary>A turn sent by the user and finished, with nothing typed since, can end.</summary>
    [Fact]
    public void Allows_after_a_turn_the_user_sent()
    {
        DateTimeOffset send = TestData.Now;
        _tracker.Observe(_tab, Working, send + TimeSpan.FromMilliseconds(400), send);
        _tracker.Observe(_tab, Idle, send + TimeSpan.FromMinutes(1), send);

        bool allowed = _tracker.AllowsSleep(_tab, send);

        Assert.True(allowed);
    }

    /// <summary>A resumed session that shows the waiting mark at once, never typed in, can end.</summary>
    [Fact]
    public void Allows_a_resumed_session_never_typed_in()
    {
        _tracker.Observe(_tab, Idle, TestData.Now, Never);

        bool allowed = _tracker.AllowsSleep(_tab, Never);

        Assert.True(allowed);
    }

    /// <summary>A draft typed after the turn ended blocks.</summary>
    [Fact]
    public void Refuses_a_draft_typed_after_the_turn()
    {
        DateTimeOffset send = TestData.Now;
        _tracker.Observe(_tab, Working, send + TimeSpan.FromMilliseconds(400), send);
        _tracker.Observe(_tab, Idle, send + TimeSpan.FromMinutes(1), send);

        bool allowed = _tracker.AllowsSleep(_tab, send + TimeSpan.FromMinutes(2));

        Assert.False(allowed);
    }

    /// <summary>A draft typed under the waiting mark, then a turn the session started on its own, still blocks.</summary>
    [Fact]
    public void Refuses_a_draft_followed_by_a_turn_the_session_started_alone()
    {
        DateTimeOffset draft = TestData.Now;
        _tracker.Observe(_tab, Idle, draft - TimeSpan.FromMinutes(1), Never);
        _tracker.Observe(_tab, Working, draft + TimeSpan.FromMinutes(5), draft);
        _tracker.Observe(_tab, Idle, draft + TimeSpan.FromMinutes(6), draft);

        bool allowed = _tracker.AllowsSleep(_tab, draft);

        Assert.False(allowed);
    }

    /// <summary>A working session cannot end.</summary>
    [Fact]
    public void Refuses_while_the_session_works()
    {
        _tracker.Observe(_tab, Working, TestData.Now, Never);

        bool allowed = _tracker.AllowsSleep(_tab, Never);

        Assert.False(allowed);
    }

    /// <summary>A tab never seen with a mark is not known to wait.</summary>
    [Fact]
    public void Refuses_a_tab_without_any_mark()
    {
        _tracker.Observe(_tab, Plain, TestData.Now, Never);

        bool allowed = _tracker.AllowsSleep(_tab, Never);

        Assert.False(allowed);
    }

    /// <summary>A title without a mark does not date a new turn end.</summary>
    [Fact]
    public void Ignores_titles_without_a_mark()
    {
        DateTimeOffset draft = TestData.Now;
        _tracker.Observe(_tab, Idle, draft - TimeSpan.FromMinutes(1), Never);
        _tracker.Observe(_tab, Plain, draft + TimeSpan.FromSeconds(1), draft);
        _tracker.Observe(_tab, Idle, draft + TimeSpan.FromMinutes(2), draft);

        bool allowed = _tracker.AllowsSleep(_tab, draft);

        Assert.False(allowed);
    }

    /// <summary>Repeated working titles (the spinner turning) keep the turn start of the first one.</summary>
    [Fact]
    public void Keeps_the_first_turn_start_while_the_spinner_turns()
    {
        DateTimeOffset send = TestData.Now;
        _tracker.Observe(_tab, Working, send + TimeSpan.FromMilliseconds(400), send);
        _tracker.Observe(_tab, Working, send + TimeSpan.FromSeconds(30), send);
        _tracker.Observe(_tab, Idle, send + TimeSpan.FromMinutes(1), send);

        bool allowed = _tracker.AllowsSleep(_tab, send);

        Assert.True(allowed);
    }

    /// <summary>A question asked while the tab was watched still blocks.</summary>
    [Fact]
    public void Refuses_while_a_question_waits()
    {
        _tracker.Observe(_tab, Idle, TestData.Now, Never);
        _tracker.AskQuestion(_tab, TestData.Now + TimeSpan.FromSeconds(1));

        bool allowed = _tracker.AllowsSleep(_tab, Never);

        Assert.False(allowed);
    }

    /// <summary>A question is answered once the session works again after a key press of the user.</summary>
    [Fact]
    public void Clears_a_question_answered_by_a_key_press()
    {
        DateTimeOffset asked = TestData.Now;
        _tracker.AskQuestion(_tab, asked);

        _tracker.Observe(_tab, Working, asked + TimeSpan.FromSeconds(5), asked + TimeSpan.FromSeconds(4));

        Assert.False(_tracker.HasPendingQuestion(_tab));
    }

    /// <summary>A working title without any key press since the question keeps it pending.</summary>
    [Fact]
    public void Keeps_a_question_when_the_session_works_without_a_key_press()
    {
        DateTimeOffset asked = TestData.Now;
        _tracker.AskQuestion(_tab, asked);

        _tracker.Observe(_tab, Working, asked + TimeSpan.FromSeconds(5), asked - TimeSpan.FromSeconds(1));

        Assert.True(_tracker.HasPendingQuestion(_tab));
    }

    /// <summary>A waiting title keeps a question pending, whatever was typed.</summary>
    [Fact]
    public void Keeps_a_question_on_a_waiting_title()
    {
        DateTimeOffset asked = TestData.Now;
        _tracker.AskQuestion(_tab, asked);

        _tracker.Observe(_tab, Idle, asked + TimeSpan.FromSeconds(5), asked + TimeSpan.FromSeconds(4));

        Assert.True(_tracker.HasPendingQuestion(_tab));
    }

    /// <summary>Forgetting a tab clears its turns and its question.</summary>
    [Fact]
    public void Forgetting_a_tab_clears_everything()
    {
        _tracker.Observe(_tab, Idle, TestData.Now, Never);
        _tracker.AskQuestion(_tab, TestData.Now);

        _tracker.Forget(_tab);

        Assert.False(_tracker.HasPendingQuestion(_tab));
        Assert.False(_tracker.AllowsSleep(_tab, Never));
    }

    /// <summary>The turns of one tab say nothing of another.</summary>
    [Fact]
    public void Keeps_tabs_apart()
    {
        TabId other = new(Guid.NewGuid());
        _tracker.Observe(_tab, Idle, TestData.Now, Never);

        bool allowed = _tracker.AllowsSleep(other, Never);

        Assert.False(allowed);
    }
}
