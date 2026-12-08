using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClaudeSessions.Core.Application;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ClaudeSessions.Tests.Core.Application;

/// <summary>Picking the tabs to put to sleep because their session runs an older Claude Code than the installed one.</summary>
// category N/A §13.4 (malicious): candidates come from the app's own views and versions from its own WSL probe; no trust boundary is crossed (the probe output parser is tested in TabActivityReportTests).
public sealed class OutdatedTabSleepTests
{
    private const string Old = "2.1.325";
    private const string New = "2.1.326";
    private static readonly DateTimeOffset LongAgo = TestData.Now - TimeSpan.FromMinutes(10);

    private readonly FakeTabActivityProbe _probe = new();
    private readonly InMemoryPreferencesStore _preferences = new(ViewPreferences.None);
    private readonly OutdatedTabSleep _service;

    /// <summary>Creates the service on a fixed clock, with no saved preference.</summary>
    public OutdatedTabSleepTests()
    {
        _service = new OutdatedTabSleep(_preferences, _probe, new FakeTimeProvider(TestData.Now));
    }

    /// <summary>A quiet tab on an older version is picked.</summary>
    [Fact]
    public async Task Picks_a_quiet_tab_on_an_older_version()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, Old, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Equal([tab], picked);
    }

    /// <summary>A tab on the installed version stays.</summary>
    [Fact]
    public async Task Keeps_a_tab_on_the_installed_version()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, New, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Empty(picked);
    }

    /// <summary>A tab whose version is unknown (no claude found, an npm install) stays.</summary>
    [Fact]
    public async Task Keeps_a_tab_whose_version_is_unknown()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, null, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Empty(picked);
    }

    /// <summary>Without a known installed version, nothing is picked.</summary>
    [Fact]
    public async Task Picks_nothing_when_the_installed_version_is_unknown()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, Old, null));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Empty(picked);
    }

    /// <summary>When the probe fails, nothing is picked.</summary>
    [Fact]
    public async Task Picks_nothing_when_the_probe_fails()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, null);

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Empty(picked);
    }

    /// <summary>A tab running a child process (a background command, a monitor) stays.</summary>
    [Fact]
    public async Task Keeps_a_tab_running_a_child_process()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 1, Old, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Empty(picked);
    }

    /// <summary>A tab whose transcript was written less than the quiet delay ago stays.</summary>
    [Fact]
    public async Task Keeps_a_tab_whose_transcript_was_just_written()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(TestData.Now - TimeSpan.FromSeconds(30), 0, Old, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Empty(picked);
    }

    /// <summary>A transcript written exactly the quiet delay ago is quiet enough.</summary>
    [Fact]
    public async Task Picks_a_tab_quiet_for_exactly_the_delay()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(TestData.Now - OutdatedTabSleep.QuietDelay, 0, Old, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Equal([tab], picked);
    }

    /// <summary>A session without a transcript counts as quiet.</summary>
    [Fact]
    public async Task Picks_a_tab_without_a_transcript()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(null, 0, Old, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Equal([tab], picked);
    }

    /// <summary>A tab already put to sleep for the installed version is not picked again, which stops any relaunch loop.</summary>
    [Fact]
    public async Task Does_not_pick_a_tab_twice_for_the_same_installed_version()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, Old, New));
        _service.RecordSleep(tab.TabId, New);

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab with { LastLaunch = TestData.Now }]);

        Assert.Empty(picked);
    }

    /// <summary>A tab put to sleep for an earlier installed version is picked again for a newer one.</summary>
    [Fact]
    public async Task Picks_a_tab_again_for_a_newer_installed_version()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, New, "2.1.327"));
        _service.RecordSleep(tab.TabId, New);

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Equal([tab], picked);
    }

    /// <summary>Without a candidate, WSL is not asked at all.</summary>
    [Fact]
    public async Task Reads_nothing_without_a_candidate()
    {
        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([]);

        Assert.Empty(picked);
        Assert.Equal(0, _probe.Reads);
    }

    /// <summary>Once every launch is known to run the installed version, a pass costs a single read.</summary>
    [Fact]
    public async Task Reads_once_per_pass_when_every_version_is_known_and_current()
    {
        OutdatedCandidate first = Candidate();
        OutdatedCandidate second = Candidate();
        _probe.Answer(first.TabId, new TabActivity(LongAgo, 0, New, New));
        _probe.Answer(second.TabId, new TabActivity(LongAgo, 0, New, New));
        await _service.SelectAsync([first, second]);
        int before = _probe.Reads;

        await _service.SelectAsync([first, second]);

        Assert.Equal(1, _probe.Reads - before);
    }

    /// <summary>A new launch of a tab runs another process, so its version is read again instead of trusting the cache.</summary>
    [Fact]
    public async Task Reads_the_version_again_after_a_new_launch()
    {
        OutdatedCandidate first = Candidate();
        OutdatedCandidate second = Candidate();
        _probe.Answer(first.TabId, new TabActivity(LongAgo, 0, New, New));
        _probe.Answer(second.TabId, new TabActivity(LongAgo, 0, New, New));
        await _service.SelectAsync([first, second]);
        OutdatedCandidate relaunched = second with { LastLaunch = TestData.Now };
        _probe.Answer(second.TabId, new TabActivity(LongAgo, 0, Old, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([first, relaunched]);

        Assert.Equal([relaunched], picked);
    }

    /// <summary>The cached version of an unchanged launch is trusted: a tab once seen current is not read again.</summary>
    [Fact]
    public async Task Trusts_the_cached_version_of_an_unchanged_launch()
    {
        OutdatedCandidate first = Candidate();
        OutdatedCandidate second = Candidate();
        _probe.Answer(first.TabId, new TabActivity(LongAgo, 0, New, New));
        _probe.Answer(second.TabId, new TabActivity(LongAgo, 0, New, New));
        await _service.SelectAsync([first, second]);
        _probe.Answer(second.TabId, new TabActivity(LongAgo, 0, Old, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([first, second]);

        Assert.Empty(picked);
    }

    /// <summary>Only the outdated tabs among several are picked.</summary>
    [Fact]
    public async Task Picks_only_the_outdated_tabs_among_several()
    {
        OutdatedCandidate current = Candidate();
        OutdatedCandidate outdated = Candidate();
        _probe.Answer(current.TabId, new TabActivity(LongAgo, 0, New, New));
        _probe.Answer(outdated.TabId, new TabActivity(LongAgo, 0, Old, New));

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([current, outdated]);

        Assert.Equal([outdated], picked);
    }

    /// <summary>The installed version read by a pass is exposed, for recording the sleep.</summary>
    [Fact]
    public async Task Exposes_the_installed_version_read()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, Old, New));

        await _service.SelectAsync([tab]);

        Assert.Equal(New, _service.InstalledVersion);
    }

    /// <summary>Forgetting a closed tab drops what was recorded for it.</summary>
    [Fact]
    public async Task Forgetting_a_tab_drops_its_recorded_sleep()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, Old, New));
        _service.RecordSleep(tab.TabId, New);

        _service.Forget(tab.TabId);
        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Equal([tab], picked);
    }

    /// <summary>Without a saved choice, outdated tabs are put to sleep.</summary>
    [Fact]
    public void Starts_on_without_a_saved_choice()
    {
        OutdatedTabSleep service = new(new InMemoryPreferencesStore(ViewPreferences.None), _probe, new FakeTimeProvider(TestData.Now));

        bool enabled = service.IsEnabled;

        Assert.True(enabled);
    }

    /// <summary>A saved choice to keep outdated tabs awake is read back.</summary>
    [Fact]
    public void Starts_off_when_the_saved_choice_is_off()
    {
        OutdatedTabSleep service = new(new InMemoryPreferencesStore(ViewPreferences.None with { SleepOutdatedTabs = false }), _probe, new FakeTimeProvider(TestData.Now));

        bool enabled = service.IsEnabled;

        Assert.False(enabled);
    }

    /// <summary>While turned off, a quiet tab on an older version stays awake, and nothing is read.</summary>
    [Fact]
    public async Task Picks_nothing_and_reads_nothing_while_turned_off()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, Old, New));
        _service.SetEnabled(false);

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Empty(picked);
        Assert.Equal(0, _probe.Reads);
    }

    /// <summary>Turning it off saves the choice beside the other preferences.</summary>
    [Fact]
    public void Turning_it_off_saves_the_choice_and_keeps_the_other_preferences()
    {
        InMemoryPreferencesStore store = new(new ViewPreferences(14, 3, 8));
        OutdatedTabSleep service = new(store, _probe, new FakeTimeProvider(TestData.Now));

        bool changed = service.SetEnabled(false);

        Assert.True(changed);
        Assert.Equal(new ViewPreferences(14, 3, 8, false), store.Saved);
    }

    /// <summary>Choosing the state already in force saves nothing.</summary>
    [Fact]
    public void Choosing_the_same_state_saves_nothing()
    {
        bool changed = _service.SetEnabled(true);

        Assert.False(changed);
        Assert.Equal(0, _preferences.SaveCount);
    }

    /// <summary>Turned back on, a quiet tab on an older version is picked again.</summary>
    [Fact]
    public async Task Picks_again_once_turned_back_on()
    {
        OutdatedCandidate tab = Candidate();
        _probe.Answer(tab.TabId, new TabActivity(LongAgo, 0, Old, New));
        _service.SetEnabled(false);
        _service.SetEnabled(true);

        IReadOnlyList<OutdatedCandidate> picked = await _service.SelectAsync([tab]);

        Assert.Equal([tab], picked);
    }

    private static OutdatedCandidate Candidate()
    {
        SessionTab tab = TestData.Tab();
        return new OutdatedCandidate(tab.Id, tab.SessionId, LongAgo, LongAgo);
    }
}
