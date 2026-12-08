using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClaudeSessions.Core.Application;
using ClaudeSessions.Core.Application.Dto;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ClaudeSessions.Tests.Core.Application;

/// <summary>
/// Whether the session process of each tab exists: started when shown, put to sleep on request, when idle
/// or when outdated, resumed, failed. The sleep rules transcribe, case by case, the conditions the window
/// applied before they moved here: CanSleepNow (SessionWindowView.cs:641-644) for a manual sleep,
/// SleepIfUnchanged (:112-120) for an idle one, CanEndQuietly (:635-639) and SleepOutdatedIfUnchanged
/// (:136-147) for an outdated one, and the pass of WindowCoordinator.cs:647-689.
/// </summary>
// category N/A §13.4 (malicious): every input comes from the app's own views, terminals and WSL probe; titles are parsed and tested in SessionTitleTests, probe output in TabActivityReportTests.
public sealed class TabLifecycleServiceTests
{
    private const string Old = "2.1.336";
    private const string New = "2.1.337";
    private static readonly SessionTitle Working = SessionTitle.Parse("◐ Fix the hook");
    private static readonly SessionTitle Idle = SessionTitle.Parse("✳ Fix the hook");

    private readonly SessionTab _tab = TestData.Tab();
    private readonly SessionTab _other = TestData.Tab();
    private readonly SessionWindow _window;
    private readonly WorkspaceHarness _workspace;
    private readonly FakeTerminalHost _host = new();
    private readonly FakeTabVisibility _visibility = new();
    private readonly FakeTabActivityProbe _probe = new();
    private readonly FakeTimeProvider _clock = new(TestData.Now);
    private readonly InMemoryPreferencesStore _preferences = new(ViewPreferences.None with { SuspendAfterHours = 1 });
    private readonly OutdatedTabSleep _outdated;
    private readonly TabLifecycleService _service;
    private readonly List<TabId> _changes = [];

    /// <summary>Creates the service over one open window of two registered tabs, idle sleep after 1 h, outdated sleep on.</summary>
    public TabLifecycleServiceTests()
    {
        _window = TestData.Window(WindowStatus.Open, _tab, _other);
        _workspace = WorkspaceHarness.Loaded(_window);
        _outdated = new OutdatedTabSleep(_preferences, _probe, _clock);
        _service = new TabLifecycleService(_host, _visibility, _workspace.Service, new IdleSuspensionService(_preferences, _probe, _clock), _outdated, _clock);
        _service.Register(_tab.Id);
        _service.Register(_other.Id);
        _service.RunChanged += _changes.Add;
    }

    // Starting

    /// <summary>A dormant tab shown for the first time starts its session, resumed in its directory.</summary>
    [Fact]
    public void Starts_a_dormant_tab_when_it_is_shown()
    {
        bool started = _service.EnsureRunning(_tab.Id);

        Assert.True(started);
        Assert.Equal(TabRunState.Running, _service.StateOf(_tab.Id));
        Assert.Equal(new TabLaunchRequest(_tab.Id, _tab.SessionId, _tab.Cwd), Assert.Single(_host.Launches));
    }

    /// <summary>Starting a tab tells the views.</summary>
    [Fact]
    public void Starting_a_tab_tells_the_views()
    {
        _service.EnsureRunning(_tab.Id);

        Assert.Equal([_tab.Id], _changes);
    }

    /// <summary>Showing a running tab again starts nothing.</summary>
    [Fact]
    public void Showing_a_running_tab_again_starts_nothing()
    {
        _service.EnsureRunning(_tab.Id);

        bool started = _service.EnsureRunning(_tab.Id);

        Assert.False(started);
        Assert.Single(_host.Launches);
    }

    /// <summary>Showing a failed tab keeps its banner instead of starting it.</summary>
    [Fact]
    public void Showing_a_failed_tab_keeps_it_failed()
    {
        Fail(_tab, 1);

        bool started = _service.EnsureRunning(_tab.Id);

        Assert.False(started);
        Assert.Equal(TabRunState.Failed, _service.StateOf(_tab.Id));
    }

    /// <summary>A tab put to sleep starts again when shown, which is all waking takes.</summary>
    [Fact]
    public void Showing_a_sleeping_tab_wakes_it()
    {
        RunWaiting(_tab);
        _service.Suspend(_tab.Id, DormancyReason.Manual);

        bool started = _service.EnsureRunning(_tab.Id);

        Assert.True(started);
        Assert.Equal(2, _host.Launches.Count);
    }

    /// <summary>A tab that is not followed (closed, or its window closed) never starts.</summary>
    [Fact]
    public void Never_starts_a_tab_not_followed()
    {
        _service.Forget(_tab.Id);

        bool started = _service.EnsureRunning(_tab.Id);

        Assert.False(started);
        Assert.Empty(_host.Launches);
    }

    /// <summary>Nothing starts once the app shuts down.</summary>
    [Fact]
    public void Starts_nothing_once_the_app_shuts_down()
    {
        _workspace.Service.BeginShutdown();

        bool started = _service.EnsureRunning(_tab.Id);

        Assert.False(started);
        Assert.Empty(_host.Launches);
    }

    /// <summary>A failed tab resumes on request.</summary>
    [Fact]
    public void Resumes_a_failed_tab()
    {
        Fail(_tab, 1);

        bool started = _service.Resume(_tab.Id);

        Assert.True(started);
        Assert.Equal(TabRunState.Running, _service.StateOf(_tab.Id));
        Assert.Null(_service.ExitCodeOf(_tab.Id));
    }

    /// <summary>Resuming a running tab does not start a second process.</summary>
    [Fact]
    public void Resuming_a_running_tab_does_nothing()
    {
        _service.EnsureRunning(_tab.Id);

        bool started = _service.Resume(_tab.Id);

        Assert.False(started);
        Assert.Single(_host.Launches);
    }

    /// <summary>« Nouvelle session ici » starts the tab on a new session, running and not failed.</summary>
    [Fact]
    public void Renewing_a_failed_tab_starts_it_on_a_new_session()
    {
        SessionId failedSession = _tab.SessionId;
        Fail(_tab, 1);

        bool started = _service.Renew(_tab.Id);

        Assert.True(started);
        Assert.Equal(TabRunState.Running, _service.StateOf(_tab.Id));
        Assert.NotEqual(failedSession, _host.Launches[^1].SessionId);
    }

    /// <summary>A start forgets the title of the previous process, which no longer tells anything.</summary>
    [Fact]
    public void A_start_forgets_the_previous_title()
    {
        RunWaiting(_tab);
        _service.Suspend(_tab.Id, DormancyReason.Manual);

        _service.EnsureRunning(_tab.Id);

        Assert.Null(_service.Signals.StatusOf(_tab.Id));
    }

    // Manual sleep (CanSleepNow: running and idle title)

    /// <summary>A running session waiting for the user goes to sleep on request: its process ends and the views are told.</summary>
    [Fact]
    public void Puts_a_waiting_tab_to_sleep_on_request()
    {
        RunWaiting(_tab);
        _changes.Clear();

        bool slept = _service.Suspend(_tab.Id, DormancyReason.Manual);

        Assert.True(slept);
        Assert.Equal([_tab.Id], _host.Terminations);
        Assert.Equal(TabRunState.Dormant, _service.StateOf(_tab.Id));
        Assert.Equal(DormancyReason.Manual, _service.ReasonOf(_tab.Id));
        Assert.Equal([_tab.Id], _changes);
    }

    /// <summary>The tab shown in the active window can be put to sleep on request.</summary>
    [Fact]
    public void Puts_the_tab_on_screen_to_sleep_on_request()
    {
        RunWaiting(_tab);
        _visibility.Set(_tab.Id, TabVisibility.OnScreen);

        bool slept = _service.Suspend(_tab.Id, DormancyReason.Manual);

        Assert.True(slept);
    }

    /// <summary>A working session is never put to sleep, which would end its turn.</summary>
    [Fact]
    public void Refuses_to_put_a_working_session_to_sleep()
    {
        _service.EnsureRunning(_tab.Id);
        _service.OnTitle(_tab.Id, Working, false);

        bool slept = _service.Suspend(_tab.Id, DormancyReason.Manual);

        Assert.False(slept);
        Assert.Empty(_host.Terminations);
    }

    /// <summary>A session that gave no state mark yet may be working: it stays awake.</summary>
    [Fact]
    public void Refuses_to_put_a_session_without_a_mark_to_sleep()
    {
        _service.EnsureRunning(_tab.Id);

        bool slept = _service.Suspend(_tab.Id, DormancyReason.Manual);

        Assert.False(slept);
    }

    /// <summary>A dormant tab has nothing to put to sleep.</summary>
    [Fact]
    public void Refuses_to_put_a_dormant_tab_to_sleep()
    {
        bool slept = _service.Suspend(_tab.Id, DormancyReason.Manual);

        Assert.False(slept);
        Assert.Empty(_host.Terminations);
    }

    /// <summary>« Not started » is a state, never a reason to end a session.</summary>
    [Fact]
    public void Refuses_not_started_as_a_reason_to_sleep()
    {
        RunWaiting(_tab);

        bool slept = _service.Suspend(_tab.Id, DormancyReason.NotStarted);

        Assert.False(slept);
    }

    /// <summary>Putting the other tabs to sleep keeps the one asked for, and skips the working ones.</summary>
    [Fact]
    public void Puts_the_other_waiting_tabs_to_sleep()
    {
        SessionTab working = TestData.Tab();
        _window.AddTab(working);
        _service.Register(working.Id);
        RunWaiting(_tab);
        RunWaiting(_other);
        _service.EnsureRunning(working.Id);
        _service.OnTitle(working.Id, Working, false);

        int slept = _service.SuspendOthers([_tab.Id, _other.Id, working.Id], _tab.Id);

        Assert.Equal(1, slept);
        Assert.Equal([_other.Id], _host.Terminations);
    }

    // Exit of a process

    /// <summary>A session that fails makes its tab failed, with its exit code, and the views are told.</summary>
    [Fact]
    public void Marks_a_tab_failed_when_its_session_fails()
    {
        _service.EnsureRunning(_tab.Id);
        _changes.Clear();

        TabExitOutcome outcome = _service.OnExited(_window.Id, _tab.Id, 2);

        Assert.Equal(TabExitOutcome.KeepWithError, outcome);
        Assert.Equal(TabRunState.Failed, _service.StateOf(_tab.Id));
        Assert.Equal(2, _service.ExitCodeOf(_tab.Id));
        Assert.Equal([_tab.Id], _changes);
    }

    /// <summary>A session that ends with code 0 (/exit) closes its tab in the workspace.</summary>
    [Fact]
    public void Closes_the_tab_whose_session_exits_normally()
    {
        _service.EnsureRunning(_tab.Id);

        TabExitOutcome outcome = _service.OnExited(_window.Id, _tab.Id, 0);

        Assert.Equal(TabExitOutcome.TabClosed, outcome);
        Assert.False(_window.Contains(_tab.Id));
    }

    /// <summary>An exit reported after a sleep changes nothing: the tab stays asleep and in its window.</summary>
    [Fact]
    public void Ignores_an_exit_reported_after_a_sleep()
    {
        RunWaiting(_tab);
        _service.Suspend(_tab.Id, DormancyReason.Manual);

        TabExitOutcome outcome = _service.OnExited(_window.Id, _tab.Id, 0);

        Assert.Equal(TabExitOutcome.Ignored, outcome);
        Assert.True(_window.Contains(_tab.Id));
        Assert.Equal(DormancyReason.Manual, _service.ReasonOf(_tab.Id));
    }

    /// <summary>A process that ends during the shutdown leaves its tab dormant, and nothing starts it again.</summary>
    [Fact]
    public void A_process_ending_during_the_shutdown_leaves_its_tab_dormant()
    {
        _service.EnsureRunning(_tab.Id);
        _workspace.Service.BeginShutdown();

        TabExitOutcome outcome = _service.OnExited(_window.Id, _tab.Id, 0);

        Assert.Equal(TabExitOutcome.Ignored, outcome);
        Assert.Equal(TabRunState.Dormant, _service.StateOf(_tab.Id));
        Assert.False(_service.EnsureRunning(_tab.Id));
    }

    /// <summary>A failed tab leaves the running tabs, so that the session sync no longer follows it.</summary>
    [Fact]
    public void A_failed_tab_is_not_counted_as_running()
    {
        _service.EnsureRunning(_tab.Id);
        _service.EnsureRunning(_other.Id);

        _service.OnExited(_window.Id, _tab.Id, 1);

        Assert.Equal([_other.Id], _service.RunningTabIds);
    }

    /// <summary>A forgotten tab, whose window was closed, is no longer counted as running.</summary>
    [Fact]
    public void A_forgotten_tab_is_not_counted_as_running()
    {
        _service.EnsureRunning(_tab.Id);

        _service.Forget(_tab.Id);

        Assert.Empty(_service.RunningTabIds);
    }

    // Signals

    /// <summary>An approval asked for a tab that is not followed is not recorded.</summary>
    [Fact]
    public void Ignores_an_approval_asked_for_a_tab_not_followed()
    {
        _service.Forget(_tab.Id);

        bool waiting = _service.OnApprovalRequested(_tab.Id, false);

        Assert.False(waiting);
        Assert.False(_service.Signals.AsksApproval(_tab.Id));
    }

    // Idle pass (SleepIfUnchanged + IdleSuspensionService)

    /// <summary>A hidden tab untouched and quiet for the delay is put to sleep by the pass.</summary>
    [Fact]
    public async Task The_pass_puts_an_idle_hidden_tab_to_sleep()
    {
        RunWaiting(_tab);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0));
        _clock.Advance(TimeSpan.FromHours(2));

        await _service.SleepPassAsync();

        Assert.Equal(DormancyReason.Idle, _service.ReasonOf(_tab.Id));
        Assert.Equal(TabRunState.Dormant, _service.StateOf(_tab.Id));
    }

    /// <summary>The tab on screen never sleeps for idleness.</summary>
    [Fact]
    public async Task The_pass_keeps_the_tab_on_screen_awake()
    {
        RunWaiting(_tab);
        _visibility.Set(_tab.Id, TabVisibility.OnScreen);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0));
        _clock.Advance(TimeSpan.FromHours(2));

        await _service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, _service.StateOf(_tab.Id));
    }

    /// <summary>The selected tab of a window in the background may sleep for idleness, as before.</summary>
    [Fact]
    public async Task The_pass_puts_an_idle_selected_tab_of_a_background_window_to_sleep()
    {
        RunWaiting(_tab);
        _visibility.Set(_tab.Id, TabVisibility.Selected);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0));
        _clock.Advance(TimeSpan.FromHours(2));

        await _service.SleepPassAsync();

        Assert.Equal(DormancyReason.Idle, _service.ReasonOf(_tab.Id));
    }

    /// <summary>A tab the user touches while the pass reads its activity stays awake.</summary>
    [Fact]
    public async Task The_pass_keeps_awake_a_tab_touched_during_the_read()
    {
        RunWaiting(_tab);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0));
        _clock.Advance(TimeSpan.FromHours(2));
        _probe.DuringRead = () => _service.MarkSeen(_tab.Id);

        await _service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, _service.StateOf(_tab.Id));
    }

    /// <summary>A tab the user brings on screen while the pass reads its activity stays awake.</summary>
    [Fact]
    public async Task The_pass_keeps_awake_a_tab_brought_on_screen_during_the_read()
    {
        RunWaiting(_tab);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0));
        _clock.Advance(TimeSpan.FromHours(2));
        _probe.DuringRead = () => _visibility.Set(_tab.Id, TabVisibility.OnScreen);

        await _service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, _service.StateOf(_tab.Id));
    }

    /// <summary>A tab whose window closes while the pass reads its activity is left alone.</summary>
    [Fact]
    public async Task The_pass_skips_a_tab_forgotten_during_the_read()
    {
        RunWaiting(_tab);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0));
        _clock.Advance(TimeSpan.FromHours(2));
        _probe.DuringRead = () => _service.Forget(_tab.Id);

        await _service.SleepPassAsync();

        Assert.Empty(_host.Terminations);
    }

    /// <summary>Nothing is put to sleep once the shutdown began during the read.</summary>
    [Fact]
    public async Task The_pass_puts_nothing_to_sleep_once_the_shutdown_began()
    {
        RunWaiting(_tab);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0));
        _clock.Advance(TimeSpan.FromHours(2));
        _probe.DuringRead = _workspace.Service.BeginShutdown;

        await _service.SleepPassAsync();

        Assert.Empty(_host.Terminations);
    }

    // Outdated pass (CanEndQuietly + SleepOutdatedIfUnchanged + OutdatedTabSleep)

    /// <summary>A hidden quiet tab on an older Claude Code is put to sleep, once for this installed version.</summary>
    [Fact]
    public async Task The_pass_puts_an_outdated_tab_to_sleep_once_per_version()
    {
        TabLifecycleService service = WithoutIdleSleep();
        RunWaiting(service, _tab);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0, Old, New));
        _clock.Advance(TimeSpan.FromMinutes(10));
        await service.SleepPassAsync();
        service.EnsureRunning(_tab.Id);
        service.OnTitle(_tab.Id, Idle, false);

        await service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, service.StateOf(_tab.Id));
        Assert.Single(_host.Terminations);
    }

    /// <summary>The first outdated pass puts the tab to sleep with the outdated reason.</summary>
    [Fact]
    public async Task The_pass_records_the_outdated_reason()
    {
        TabLifecycleService service = WithoutIdleSleep();
        RunWaiting(service, _tab);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0, Old, New));
        _clock.Advance(TimeSpan.FromMinutes(10));

        await service.SleepPassAsync();

        Assert.Equal(DormancyReason.Outdated, service.ReasonOf(_tab.Id));
    }

    /// <summary>The selected tab of any window stays awake on an older version.</summary>
    [Fact]
    public async Task The_pass_keeps_a_selected_outdated_tab_awake()
    {
        TabLifecycleService service = WithoutIdleSleep();
        RunWaiting(service, _tab);
        _visibility.Set(_tab.Id, TabVisibility.Selected);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0, Old, New));
        _clock.Advance(TimeSpan.FromMinutes(10));

        await service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, service.StateOf(_tab.Id));
    }

    /// <summary>An outdated tab that finished working unwatched stays awake until the user looks at it.</summary>
    [Fact]
    public async Task The_pass_keeps_awake_an_outdated_tab_waiting_to_be_looked_at()
    {
        TabLifecycleService service = WithoutIdleSleep();
        service.EnsureRunning(_tab.Id);
        service.OnTitle(_tab.Id, Working, false);
        service.OnTitle(_tab.Id, Idle, false);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0, Old, New));
        _clock.Advance(TimeSpan.FromMinutes(10));

        await service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, service.StateOf(_tab.Id));
    }

    /// <summary>An outdated tab holding a draft stays awake, so that the draft is not lost.</summary>
    [Fact]
    public async Task The_pass_keeps_awake_an_outdated_tab_with_a_draft()
    {
        TabLifecycleService service = WithoutIdleSleep();
        RunWaiting(service, _tab);
        service.OnInput(_tab.Id, "half a sentence");
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0, Old, New));
        _clock.Advance(TimeSpan.FromMinutes(10));

        await service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, service.StateOf(_tab.Id));
    }

    /// <summary>An outdated tab asking for an approval stays awake.</summary>
    [Fact]
    public async Task The_pass_keeps_awake_an_outdated_tab_asking_an_approval()
    {
        TabLifecycleService service = WithoutIdleSleep();
        RunWaiting(service, _tab);
        service.OnApprovalRequested(_tab.Id, false);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0, Old, New));
        _clock.Advance(TimeSpan.FromMinutes(10));

        await service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, service.StateOf(_tab.Id));
    }

    /// <summary>An outdated tab relaunched while the pass reads its version stays awake.</summary>
    [Fact]
    public async Task The_pass_keeps_awake_an_outdated_tab_relaunched_during_the_read()
    {
        TabLifecycleService service = WithoutIdleSleep();
        RunWaiting(service, _tab);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0, Old, New));
        _clock.Advance(TimeSpan.FromMinutes(10));
        _probe.DuringRead = () =>
        {
            _probe.DuringRead = null;
            service.Renew(_tab.Id);
            service.OnTitle(_tab.Id, Idle, false);
        };

        await service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, service.StateOf(_tab.Id));
    }

    /// <summary>With the outdated sleep turned off, an outdated tab stays awake.</summary>
    [Fact]
    public async Task The_pass_keeps_outdated_tabs_awake_when_turned_off()
    {
        TabLifecycleService service = WithoutIdleSleep();
        _outdated.SetEnabled(false);
        RunWaiting(service, _tab);
        _probe.Answer(_tab.Id, new TabActivity(TestData.Now, 0, Old, New));
        _clock.Advance(TimeSpan.FromMinutes(10));

        await service.SleepPassAsync();

        Assert.Equal(TabRunState.Running, service.StateOf(_tab.Id));
    }

    private TabLifecycleService WithoutIdleSleep()
    {
        _preferences.Save(_preferences.Load() with { SuspendAfterHours = null });
        TabLifecycleService service = new(_host, _visibility, _workspace.Service, new IdleSuspensionService(_preferences, _probe, _clock), _outdated, _clock);
        service.Register(_tab.Id);
        service.Register(_other.Id);
        return service;
    }

    private void RunWaiting(SessionTab tab)
    {
        RunWaiting(_service, tab);
    }

    private static void RunWaiting(TabLifecycleService service, SessionTab tab)
    {
        service.EnsureRunning(tab.Id);
        service.OnTitle(tab.Id, Idle, false);
    }

    private void Fail(SessionTab tab, int exitCode)
    {
        _service.EnsureRunning(tab.Id);
        _service.OnExited(_window.Id, tab.Id, exitCode);
    }
}
