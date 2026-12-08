using ClaudeSessions.Core.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Core.Domain;

/// <summary>Telling whether a tab runs an older Claude Code than the installed one.</summary>
// category N/A §13.4 (malicious): versions come from the app's own WSL probe; no trust boundary is crossed (the probe output parser is tested in TabActivityReportTests).
public sealed class TabActivityTests
{
    /// <summary>Another running version than the installed one is outdated.</summary>
    [Fact]
    public void A_tab_running_another_version_is_outdated()
    {
        TabActivity activity = new(null, 0, "2.1.325", "2.1.326");

        Assert.True(activity.IsOutdated);
    }

    /// <summary>The installed version is not outdated.</summary>
    [Fact]
    public void A_tab_running_the_installed_version_is_not_outdated()
    {
        TabActivity activity = new(null, 0, "2.1.326", "2.1.326");

        Assert.False(activity.IsOutdated);
    }

    /// <summary>An unknown version on either side is never outdated.</summary>
    /// <param name="running">Running version.</param>
    /// <param name="installed">Installed version.</param>
    [Theory]
    [InlineData(null, "2.1.326")]
    [InlineData("2.1.325", null)]
    [InlineData(null, null)]
    public void An_unknown_version_is_not_outdated(string? running, string? installed)
    {
        TabActivity activity = new(null, 0, running, installed);

        Assert.False(activity.IsOutdated);
    }

    /// <summary>A newer running version than the installed one (a rollback) is outdated too: a launch would take the installed one.</summary>
    [Fact]
    public void A_tab_running_a_newer_version_after_a_rollback_is_outdated()
    {
        TabActivity activity = new(null, 0, "2.1.327", "2.1.326");

        Assert.True(activity.IsOutdated);
    }
}
