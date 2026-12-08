using System;

namespace ClaudeSessions.Core.Domain;

/// <summary>
/// The run of one tab: whether its session process exists, why not, how it last ended, and when the
/// user last launched, touched or typed into it.
/// </summary>
public sealed class TabRun
{
    /// <summary>Whether the session process exists.</summary>
    public TabRunState State { get; private set; } = TabRunState.Dormant;

    /// <summary>Why the tab has no process; meaningful only while <see cref="State"/> is <see cref="TabRunState.Dormant"/>.</summary>
    public DormancyReason Reason { get; private set; } = DormancyReason.NotStarted;

    /// <summary>Exit code of the failed process; null unless <see cref="State"/> is <see cref="TabRunState.Failed"/>.</summary>
    public int? ExitCode { get; private set; }

    /// <summary>When the session process was last launched; <see cref="DateTimeOffset.MinValue"/> before the first launch.</summary>
    public DateTimeOffset LastLaunch { get; private set; } = DateTimeOffset.MinValue;

    /// <summary>Last launch, keystroke or look of the user at the tab.</summary>
    public DateTimeOffset LastTouched { get; private set; } = DateTimeOffset.MinValue;

    /// <summary>Last write that may have changed the session's prompt; <see cref="DateTimeOffset.MinValue"/> when none since the launch.</summary>
    public DateTimeOffset LastTyping { get; private set; } = DateTimeOffset.MinValue;

    /// <summary>True when the session process runs.</summary>
    public bool IsRunning => State == TabRunState.Running;

    /// <summary>Records a launch of the session process: running, touched now, nothing typed yet.</summary>
    /// <param name="now">The time of the launch.</param>
    public void MarkLaunched(DateTimeOffset now)
    {
        State = TabRunState.Running;
        Reason = DormancyReason.NotStarted;
        ExitCode = null;
        LastLaunch = now;
        LastTouched = now;
        LastTyping = DateTimeOffset.MinValue;
    }

    /// <summary>Records that the user wrote to the session or looked at it.</summary>
    /// <param name="now">The time of the touch.</param>
    /// <param name="typing">True when the write may have changed the session's prompt.</param>
    public void MarkTouched(DateTimeOffset now, bool typing)
    {
        LastTouched = now;
        if (typing)
        {
            LastTyping = now;
        }
    }

    /// <summary>Records that the session process is gone without an error.</summary>
    /// <param name="reason">Why.</param>
    public void MarkDormant(DormancyReason reason)
    {
        State = TabRunState.Dormant;
        Reason = reason;
        ExitCode = null;
    }

    /// <summary>Records that the session process ended with an error.</summary>
    /// <param name="exitCode">Its exit code.</param>
    public void MarkFailed(int exitCode)
    {
        State = TabRunState.Failed;
        ExitCode = exitCode;
    }
}
