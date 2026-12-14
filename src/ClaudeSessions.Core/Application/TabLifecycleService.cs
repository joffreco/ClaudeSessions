using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Interfaces;

namespace ClaudeSessions.Core.Application;

/// <summary>
/// Decides whether the session process of each tab exists. A tab shown or written to starts; a tab is put
/// to sleep on request, after the chosen idle delay, or when it runs an older Claude Code, each under its
/// own rule; the views only show the state this service reports through <see cref="RunChanged"/>. Not
/// thread-safe: every call comes from the UI thread.
/// </summary>
public sealed class TabLifecycleService
{
    private readonly ITerminalHost _host;
    private readonly ITabVisibility _visibility;
    private readonly WorkspaceService _workspace;
    private readonly IdleSuspensionService _idle;
    private readonly OutdatedTabSleep _outdated;
    private readonly TimeProvider _clock;
    private readonly Dictionary<TabId, TabRun> _runs = [];

    /// <summary>Creates the service; it knows no tab until <see cref="Register"/>.</summary>
    /// <param name="host">Starts and stops the session processes.</param>
    /// <param name="visibility">Tells which tabs the user sees.</param>
    /// <param name="workspace">The tabs, their sessions and the end of their processes.</param>
    /// <param name="idle">Picks the tabs idle for the chosen delay.</param>
    /// <param name="outdated">Picks the tabs on an older Claude Code than the installed one.</param>
    /// <param name="clock">The clock.</param>
    public TabLifecycleService(ITerminalHost host, ITabVisibility visibility, WorkspaceService workspace, IdleSuspensionService idle, OutdatedTabSleep outdated, TimeProvider clock)
    {
        _host = host;
        _visibility = visibility;
        _workspace = workspace;
        _idle = idle;
        _outdated = outdated;
        _clock = clock;
    }

    /// <summary>Raised when a tab starts, falls asleep or fails, with the tab.</summary>
    public event Action<TabId>? RunChanged;

    /// <summary>What the sessions signal through their titles and the hook.</summary>
    public SessionSignals Signals { get; } = new();

    /// <summary>The tabs whose session process runs.</summary>
    public IEnumerable<TabId> RunningTabIds => _runs.Where(pair => pair.Value.IsRunning).Select(pair => pair.Key).ToList();

    /// <summary>Starts following a tab of an open window, dormant until it is shown.</summary>
    /// <param name="tabId">The tab.</param>
    public void Register(TabId tabId)
    {
        _runs.TryAdd(tabId, new TabRun());
    }

    /// <summary>Stops following a tab that was closed or whose window was closed; its process is already gone.</summary>
    /// <param name="tabId">The tab.</param>
    public void Forget(TabId tabId)
    {
        _runs.Remove(tabId);
        Signals.Forget(tabId);
        _outdated.Forget(tabId);
    }

    /// <summary>Whether the session process of a tab exists.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>Its state; <see cref="TabRunState.Dormant"/> for a tab not followed.</returns>
    public TabRunState StateOf(TabId tabId)
    {
        return _runs.TryGetValue(tabId, out TabRun? run) ? run.State : TabRunState.Dormant;
    }

    /// <summary>Why a dormant tab has no process.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>The reason; <see cref="DormancyReason.NotStarted"/> for a tab not followed.</returns>
    public DormancyReason ReasonOf(TabId tabId)
    {
        return _runs.TryGetValue(tabId, out TabRun? run) ? run.Reason : DormancyReason.NotStarted;
    }

    /// <summary>Exit code of a failed tab.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>The code, or null unless the tab failed.</returns>
    public int? ExitCodeOf(TabId tabId)
    {
        return _runs.GetValueOrDefault(tabId)?.ExitCode;
    }

    /// <summary>Starts a dormant tab, because it is shown or written to; a running or failed tab is left as it is.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when the tab was started.</returns>
    public bool EnsureRunning(TabId tabId)
    {
        if (!CanStart(tabId, out TabRun? run) || run.State != TabRunState.Dormant)
        {
            return false;
        }
        Start(tabId, run);
        return true;
    }

    /// <summary>Starts the session of a dormant or failed tab again, resumed; a running tab is left as it is.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when the tab was started.</returns>
    public bool Resume(TabId tabId)
    {
        if (!CanStart(tabId, out TabRun? run) || run.IsRunning)
        {
            return false;
        }
        Start(tabId, run);
        return true;
    }

    /// <summary>Gives a tab a new session in the same directory and starts it, for « Nouvelle session ici ».</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when the tab was started.</returns>
    public bool Renew(TabId tabId)
    {
        if (!CanStart(tabId, out TabRun? run))
        {
            return false;
        }
        _workspace.RenewSession(tabId);
        Start(tabId, run);
        return true;
    }

    /// <summary>
    /// Tells whether a tab may be put to sleep now for a reason. Each needs a running session waiting for
    /// the user. Manual adds nothing; Idle needs the tab off screen; Outdated needs it hidden, not waiting
    /// to be looked at, and without a draft or a pending question.
    /// </summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="reason">Why it would sleep; <see cref="DormancyReason.NotStarted"/> is never allowed.</param>
    /// <returns>True when it may.</returns>
    public bool CanSuspend(TabId tabId, DormancyReason reason)
    {
        if (!_runs.TryGetValue(tabId, out TabRun? run) || !run.IsRunning || !Signals.WaitsForUser(tabId))
        {
            return false;
        }
        return reason switch
        {
            DormancyReason.Manual => true,
            DormancyReason.Idle => _visibility.VisibilityOf(tabId) != TabVisibility.OnScreen,
            DormancyReason.Outdated => _visibility.VisibilityOf(tabId) == TabVisibility.Hidden
                && !Signals.IsWaiting(tabId)
                && Signals.AllowsEnding(tabId, run.LastTyping),
            _ => false,
        };
    }

    /// <summary>Puts a tab to sleep: ends its process and frees its terminal, if its rule allows it now.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="reason">Why it sleeps.</param>
    /// <returns>True when the tab was put to sleep.</returns>
    public bool Suspend(TabId tabId, DormancyReason reason)
    {
        if (!CanSuspend(tabId, reason))
        {
            return false;
        }
        PutToSleep(tabId, reason);
        return true;
    }

    /// <summary>Puts to sleep, on request, every tab of a list but one, each that its rule allows.</summary>
    /// <param name="tabIds">The tabs of a window.</param>
    /// <param name="kept">The tab left running.</param>
    /// <returns>How many tabs were put to sleep.</returns>
    public int SuspendOthers(IEnumerable<TabId> tabIds, TabId kept)
    {
        return tabIds.Where(tabId => tabId != kept).ToList().Count(tabId => Suspend(tabId, DormancyReason.Manual));
    }

    /// <summary>
    /// Applies the end of a tab's process. Code 0 closes the tab in the workspace, which the caller then
    /// removes; another code makes it failed. A process ended by <see cref="Suspend"/> reports no exit.
    /// </summary>
    /// <param name="windowId">The window of the tab.</param>
    /// <param name="tabId">The tab.</param>
    /// <param name="exitCode">Exit code of the process.</param>
    /// <returns>What the end of the process leads to; Ignored for a tab that was not running.</returns>
    public TabExitOutcome OnExited(WindowId windowId, TabId tabId, int exitCode)
    {
        if (!_runs.TryGetValue(tabId, out TabRun? run) || !run.IsRunning)
        {
            return TabExitOutcome.Ignored;
        }
        TabExitOutcome outcome = _workspace.OnTabExited(windowId, tabId, exitCode);
        switch (outcome)
        {
            case TabExitOutcome.KeepWithError:
                Signals.Forget(tabId);
                run.MarkFailed(exitCode);
                RunChanged?.Invoke(tabId);
                break;
            case TabExitOutcome.Ignored:
                Signals.ForgetSession(tabId);
                run.MarkDormant(DormancyReason.NotStarted);
                RunChanged?.Invoke(tabId);
                break;
            case TabExitOutcome.TabClosed:
                break;
        }
        return outcome;
    }

    /// <summary>Records what the user wrote to a tab's session.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="data">What was written.</param>
    public void OnInput(TabId tabId, string data)
    {
        _runs.GetValueOrDefault(tabId)?.MarkTouched(_clock.GetUtcNow(), TypingFilter.IsTyping(data));
    }

    /// <summary>Records that the user looks at a tab.</summary>
    /// <param name="tabId">The tab.</param>
    public void MarkSeen(TabId tabId)
    {
        _runs.GetValueOrDefault(tabId)?.MarkTouched(_clock.GetUtcNow(), false);
    }

    /// <summary>Records the last title a tab's session gave.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="title">The title.</param>
    /// <param name="watched">True when the user sees the tab right now.</param>
    /// <returns>True when the session just finished working unwatched, so that the taskbar may need a badge.</returns>
    public bool OnTitle(TabId tabId, SessionTitle title, bool watched)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        DateTimeOffset lastTyping = _runs.TryGetValue(tabId, out TabRun? run) ? run.LastTyping : now;
        return Signals.OnTitle(tabId, title, now, lastTyping, watched);
    }

    /// <summary>Records that a tab's session asks for an approval.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="watched">True when the user sees the tab right now.</param>
    /// <returns>True when the tab now waits for an approval nobody saw being asked; false for a tab not followed.</returns>
    public bool OnApprovalRequested(TabId tabId, bool watched)
    {
        return _runs.ContainsKey(tabId) && Signals.OnApprovalRequested(tabId, _clock.GetUtcNow(), watched);
    }

    /// <summary>
    /// Puts to sleep the tabs idle for the chosen delay, then the quiet tabs on an older Claude Code. Each
    /// tab picked is judged again after the slow reads, and kept when it changed meanwhile.
    /// </summary>
    /// <returns>A task that completes once both passes are done.</returns>
    public async Task SleepPassAsync()
    {
        await PutIdleTabsToSleepAsync().ConfigureAwait(true);
        await PutOutdatedTabsToSleepAsync().ConfigureAwait(true);
    }

    private async Task PutIdleTabsToSleepAsync()
    {
        List<IdleCandidate> candidates = _runs
            .Where(pair => pair.Value.IsRunning)
            .Select(pair => new IdleCandidate(pair.Key, SessionOf(pair.Key), Signals.WaitsForUser(pair.Key), _visibility.VisibilityOf(pair.Key) == TabVisibility.OnScreen, pair.Value.LastTouched))
            .ToList();
        foreach (IdleCandidate idle in await _idle.SelectAsync(candidates).ConfigureAwait(true))
        {
            if (IsUnchanged(idle.TabId, idle.LastTouched, null))
            {
                Suspend(idle.TabId, DormancyReason.Idle);
            }
        }
    }

    private async Task PutOutdatedTabsToSleepAsync()
    {
        List<OutdatedCandidate> candidates = _runs
            // A chat with the local model runs no Claude Code to be outdated.
            .Where(pair => _workspace.LaunchRequestFor(pair.Key).Kind == TabKind.Claude && CanSuspend(pair.Key, DormancyReason.Outdated))
            .Select(pair => new OutdatedCandidate(pair.Key, SessionOf(pair.Key), pair.Value.LastLaunch, pair.Value.LastTouched))
            .ToList();
        foreach (OutdatedCandidate outdated in await _outdated.SelectAsync(candidates).ConfigureAwait(true))
        {
            if (IsUnchanged(outdated.TabId, outdated.LastTouched, outdated.LastLaunch)
                && Suspend(outdated.TabId, DormancyReason.Outdated)
                && _outdated.InstalledVersion is string installed)
            {
                _outdated.RecordSleep(outdated.TabId, installed);
            }
        }
    }

    private bool IsUnchanged(TabId tabId, DateTimeOffset lastTouched, DateTimeOffset? lastLaunch)
    {
        return !_workspace.IsShuttingDown
            && _runs.TryGetValue(tabId, out TabRun? run)
            && run.LastTouched == lastTouched
            && (lastLaunch is not DateTimeOffset launch || run.LastLaunch == launch);
    }

    private bool CanStart(TabId tabId, [NotNullWhen(true)] out TabRun? run)
    {
        run = null;
        return !_workspace.IsShuttingDown && _runs.TryGetValue(tabId, out run);
    }

    private void Start(TabId tabId, TabRun run)
    {
        Signals.Forget(tabId);
        _host.Launch(_workspace.LaunchRequestFor(tabId));
        run.MarkLaunched(_clock.GetUtcNow());
        RunChanged?.Invoke(tabId);
    }

    private void PutToSleep(TabId tabId, DormancyReason reason)
    {
        _host.Terminate(tabId);
        Signals.ForgetSession(tabId);
        _runs[tabId].MarkDormant(reason);
        RunChanged?.Invoke(tabId);
    }

    private SessionId SessionOf(TabId tabId)
    {
        return _workspace.LaunchRequestFor(tabId).SessionId;
    }
}
