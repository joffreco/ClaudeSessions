using System;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Core.Domain;

/// <summary>The run of one tab: its state and the times the user launched, touched and typed into it.</summary>
// category N/A §13.4 (malicious): the run is fed by the app's own terminal events, no trust boundary is crossed.
public sealed class TabRunTests
{
    private static readonly DateTimeOffset Later = TestData.Now + TimeSpan.FromMinutes(5);

    /// <summary>A new tab has no process, and was never started.</summary>
    [Fact]
    public void Starts_dormant_and_not_started()
    {
        TabRun run = new();

        Assert.Equal(TabRunState.Dormant, run.State);
        Assert.Equal(DormancyReason.NotStarted, run.Reason);
        Assert.Equal(DateTimeOffset.MinValue, run.LastLaunch);
    }

    /// <summary>A launch makes the tab run, dated and touched at the launch, with nothing typed.</summary>
    [Fact]
    public void A_launch_runs_the_tab_and_dates_it()
    {
        TabRun run = new();

        run.MarkLaunched(TestData.Now);

        Assert.True(run.IsRunning);
        Assert.Equal(TestData.Now, run.LastLaunch);
        Assert.Equal(TestData.Now, run.LastTouched);
        Assert.Equal(DateTimeOffset.MinValue, run.LastTyping);
    }

    /// <summary>A launch after a failure drops the exit code of the failure.</summary>
    [Fact]
    public void A_launch_after_a_failure_drops_its_exit_code()
    {
        TabRun run = new();
        run.MarkLaunched(TestData.Now);
        run.MarkFailed(3);

        run.MarkLaunched(Later);

        Assert.Equal(TabRunState.Running, run.State);
        Assert.Null(run.ExitCode);
    }

    /// <summary>A launch forgets what was typed into the previous process.</summary>
    [Fact]
    public void A_launch_forgets_the_typing_of_the_previous_process()
    {
        TabRun run = new();
        run.MarkLaunched(TestData.Now);
        run.MarkTouched(TestData.Now, true);

        run.MarkLaunched(Later);

        Assert.Equal(DateTimeOffset.MinValue, run.LastTyping);
    }

    /// <summary>Typing touches the tab and dates the typing.</summary>
    [Fact]
    public void Typing_touches_the_tab_and_dates_the_typing()
    {
        TabRun run = new();
        run.MarkLaunched(TestData.Now);

        run.MarkTouched(Later, true);

        Assert.Equal(Later, run.LastTouched);
        Assert.Equal(Later, run.LastTyping);
    }

    /// <summary>A look or a key that cannot change the prompt touches the tab without dating a typing.</summary>
    [Fact]
    public void A_touch_without_typing_keeps_the_last_typing()
    {
        TabRun run = new();
        run.MarkLaunched(TestData.Now);
        run.MarkTouched(TestData.Now, true);

        run.MarkTouched(Later, false);

        Assert.Equal(Later, run.LastTouched);
        Assert.Equal(TestData.Now, run.LastTyping);
    }

    /// <summary>Putting a tab to sleep records why, and it no longer runs.</summary>
    [Fact]
    public void Sleeping_records_the_reason()
    {
        TabRun run = new();
        run.MarkLaunched(TestData.Now);

        run.MarkDormant(DormancyReason.Outdated);

        Assert.False(run.IsRunning);
        Assert.Equal(TabRunState.Dormant, run.State);
        Assert.Equal(DormancyReason.Outdated, run.Reason);
    }

    /// <summary>A failure records its exit code, and the tab no longer runs.</summary>
    [Fact]
    public void A_failure_records_its_exit_code()
    {
        TabRun run = new();
        run.MarkLaunched(TestData.Now);

        run.MarkFailed(-1);

        Assert.False(run.IsRunning);
        Assert.Equal(TabRunState.Failed, run.State);
        Assert.Equal(-1, run.ExitCode);
    }

    /// <summary>Sleeping after a failure drops the exit code, which belongs to the failed state only.</summary>
    [Fact]
    public void Sleeping_after_a_failure_drops_its_exit_code()
    {
        TabRun run = new();
        run.MarkLaunched(TestData.Now);
        run.MarkFailed(2);

        run.MarkDormant(DormancyReason.NotStarted);

        Assert.Null(run.ExitCode);
    }

    /// <summary>The launch time stays when the tab sleeps, so that a later pass sees the same launch.</summary>
    [Fact]
    public void Sleeping_keeps_the_launch_time()
    {
        TabRun run = new();
        run.MarkLaunched(TestData.Now);

        run.MarkDormant(DormancyReason.Manual);

        Assert.Equal(TestData.Now, run.LastLaunch);
    }
}
