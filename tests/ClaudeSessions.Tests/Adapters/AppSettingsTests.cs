using ClaudeSessions.Adapters;
using ClaudeSessions.Core.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Adapters;

/// <summary>Paths derived from the settings.</summary>
public sealed class AppSettingsTests
{
    /// <summary>A WSL path maps to its \\wsl.localhost path.</summary>
    [Fact]
    public void Maps_a_wsl_path_to_its_windows_path()
    {
        AppSettings settings = new() { Distro = "Debian" };

        string path = settings.WindowsPathOf("/home/joff/Sources");

        Assert.Equal(@"\\wsl.localhost\Debian\home\joff\Sources", path);
    }

    /// <summary>The consignes live under the home directory of the WSL user, whatever trailing slash it carries.</summary>
    [Fact]
    public void Locates_the_consignes_under_the_wsl_home()
    {
        AppSettings settings = new() { Distro = "Ubuntu", WslHome = "/home/someone/" };

        string folder = settings.ConsignesDirectory;

        Assert.Equal(@"\\wsl.localhost\Ubuntu\home\someone\.claude\consignes", folder);
    }

    /// <summary>The transcripts live in Claude Code's projects folder under the WSL home.</summary>
    [Fact]
    public void Locates_the_transcripts_under_the_wsl_home()
    {
        AppSettings settings = new() { Distro = "Ubuntu", WslHome = "/home/someone/" };

        string folder = settings.ProjectsDirectory;

        Assert.Equal(@"\\wsl.localhost\Ubuntu\home\someone\.claude\projects", folder);
    }

    /// <summary>Without a settings file the Consignes app reads its folder every two seconds.</summary>
    [Fact]
    public void Polls_the_consignes_every_two_seconds_by_default()
    {
        AppSettings settings = new();

        Assert.Equal(2, settings.ConsignesPollSeconds);
    }

    /// <summary>Each kind of tab starts its own launcher.</summary>
    [Fact]
    public void Gives_each_kind_of_tab_its_launcher()
    {
        AppSettings settings = new() { LauncherPath = "/bin/claude-tab", MinistralLauncherPath = "/bin/connector" };

        Assert.Equal("/bin/claude-tab", settings.LauncherFor(TabKind.Claude));
        Assert.Equal("/bin/connector", settings.LauncherFor(TabKind.Ministral));
    }

    /// <summary>The local model's tabs all run in its folder; Claude Code's run where each tab is opened.</summary>
    [Fact]
    public void Fixes_the_folder_of_the_local_model_tabs_only()
    {
        AppSettings settings = new() { WslHome = "/home/someone/" };

        Assert.Equal("/home/someone/ministral", settings.FixedCwdFor(TabKind.Ministral));
        Assert.Null(settings.FixedCwdFor(TabKind.Claude));
    }

    // category N/A: error, malicious, fringe — pure string mapping of values the user sets in their own settings file.
}
