using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Interfaces;

namespace ClaudeSessions.Core.Application;

/// <summary>
/// Picks the tabs to put to sleep because their session runs an older Claude Code than the installed one,
/// so that they resume on the new version when the user comes back to them. A tab is picked once per
/// installed version, when it runs no child process and its transcript has been quiet for a while.
/// The version of a launch never changes, so it is read once per launch; the installed version is read
/// through one probe per pass, and only when there is a candidate. The user can turn it off; the choice
/// is kept with the other view preferences.
/// </summary>
public sealed class OutdatedTabSleep
{
    /// <summary>How long the transcript must have been quiet before a tab is put to sleep.</summary>
    public static readonly TimeSpan QuietDelay = TimeSpan.FromMinutes(2);

    private readonly IPreferencesStore _store;
    private readonly ITabActivityProbe _probe;
    private readonly TimeProvider _clock;
    private readonly Dictionary<TabId, (DateTimeOffset LaunchedAt, string Version)> _versions = [];
    private readonly Dictionary<TabId, string> _sleptFor = [];

    /// <summary>Creates the service, on or off as the saved preferences say.</summary>
    /// <param name="store">Where the choice to put outdated tabs to sleep is kept.</param>
    /// <param name="probe">Reads what a session did lately and the versions in play.</param>
    /// <param name="clock">The clock.</param>
    public OutdatedTabSleep(IPreferencesStore store, ITabActivityProbe probe, TimeProvider clock)
    {
        _store = store;
        _probe = probe;
        _clock = clock;
        IsEnabled = store.Load().SleepOutdatedTabs;
    }

    /// <summary>True when outdated tabs are put to sleep.</summary>
    public bool IsEnabled { get; private set; }

    /// <summary>Turns the sleep of outdated tabs on or off, and saves the choice.</summary>
    /// <param name="enabled">True to put outdated tabs to sleep.</param>
    /// <returns>True when the choice changed.</returns>
    public bool SetEnabled(bool enabled)
    {
        if (enabled == IsEnabled)
        {
            return false;
        }
        IsEnabled = enabled;
        _store.Save(_store.Load() with { SleepOutdatedTabs = enabled });
        return true;
    }

    /// <summary>The installed version read by the last pass; null before any or when unknown.</summary>
    public string? InstalledVersion { get; private set; }

    /// <summary>Picks, among the candidates, the tabs to put to sleep now; none while the sleep of outdated tabs is off.</summary>
    /// <param name="candidates">Running tabs whose session could end without losing anything.</param>
    /// <returns>The tabs to put to sleep.</returns>
    public async Task<IReadOnlyList<OutdatedCandidate>> SelectAsync(IReadOnlyCollection<OutdatedCandidate> candidates)
    {
        if (!IsEnabled || candidates.Count == 0)
        {
            return [];
        }
        OutdatedCandidate first = candidates.FirstOrDefault(candidate => KnownVersion(candidate) is null) ?? candidates.First();
        TabActivity? firstActivity = await ReadAsync(first).ConfigureAwait(true);
        if (firstActivity?.InstalledVersion is not string installed)
        {
            return [];
        }
        List<OutdatedCandidate> picked = [];
        foreach (OutdatedCandidate candidate in candidates)
        {
            if (_sleptFor.TryGetValue(candidate.TabId, out string? slept) && slept == installed)
            {
                continue;
            }
            string? known = KnownVersion(candidate);
            if (known == installed)
            {
                continue;
            }
            TabActivity? activity = ReferenceEquals(candidate, first) ? firstActivity : await ReadAsync(candidate).ConfigureAwait(true);
            if (activity is not null && (activity with { InstalledVersion = installed }).IsOutdated && IsQuiet(activity))
            {
                picked.Add(candidate);
            }
        }
        return picked;
    }

    /// <summary>Records that a tab was put to sleep for the installed version, so that it is not put to sleep again for it.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="installedVersion">The installed version it was put to sleep for.</param>
    public void RecordSleep(TabId tabId, string installedVersion)
    {
        _sleptFor[tabId] = installedVersion;
    }

    /// <summary>Forgets a closed tab.</summary>
    /// <param name="tabId">The tab.</param>
    public void Forget(TabId tabId)
    {
        _versions.Remove(tabId);
        _sleptFor.Remove(tabId);
    }

    private async Task<TabActivity?> ReadAsync(OutdatedCandidate candidate)
    {
        TabActivity? activity = await _probe.ReadAsync(candidate.TabId, candidate.SessionId).ConfigureAwait(true);
        if (activity?.RunningVersion is string running)
        {
            _versions[candidate.TabId] = (candidate.LastLaunch, running);
        }
        if (activity?.InstalledVersion is string installed)
        {
            InstalledVersion = installed;
        }
        return activity;
    }

    private string? KnownVersion(OutdatedCandidate candidate)
    {
        return _versions.TryGetValue(candidate.TabId, out (DateTimeOffset LaunchedAt, string Version) known) && known.LaunchedAt == candidate.LastLaunch
            ? known.Version
            : null;
    }

    private bool IsQuiet(TabActivity activity)
    {
        return activity.ChildProcesses == 0
            && (activity.LastTranscriptWrite is not DateTimeOffset written || written <= _clock.GetUtcNow() - QuietDelay);
    }
}
