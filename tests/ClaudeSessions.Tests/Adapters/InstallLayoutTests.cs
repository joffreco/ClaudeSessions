using System.Collections.Generic;
using System.IO;
using ClaudeSessions.Adapters;
using Xunit;

namespace ClaudeSessions.Tests.Adapters;

/// <summary>Finding the installation folder from the folder of the running app.</summary>
public sealed class InstallLayoutTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Programs", "ClaudeSessions");
    private static readonly string Sub = Path.Combine(Root, InstallLayout.ConversationsFolderName);

    /// <summary>ClaudeSessions and Consignes run from the installation folder itself.</summary>
    [Fact]
    public void Is_the_folder_of_an_app_installed_next_to_claude_sessions()
    {
        string folder = InstallLayout.FolderOf(Root, Installed(Root));

        Assert.Equal(Root, folder);
    }

    /// <summary>Conversations runs from its subfolder: the installation folder is the parent.</summary>
    [Fact]
    public void Is_the_parent_of_the_conversations_subfolder()
    {
        string folder = InstallLayout.FolderOf(Sub, Installed(Root));

        Assert.Equal(Root, folder);
    }

    /// <summary>The trailing separator AppContext.BaseDirectory ends with does not make the subfolder its own parent.</summary>
    [Fact]
    public void Ignores_a_trailing_separator()
    {
        string folder = InstallLayout.FolderOf(Sub + Path.DirectorySeparatorChar, Installed(Root));

        Assert.Equal(Root, folder);
    }

    /// <summary>Outside an installation, as in a build folder, it is the folder of the app.</summary>
    [Fact]
    public void Is_the_folder_of_the_app_outside_an_installation()
    {
        string folder = InstallLayout.FolderOf(Sub + Path.DirectorySeparatorChar, Installed());

        Assert.Equal(Sub, folder);
    }

    /// <summary>A folder at the root of a drive has no parent to look in.</summary>
    [Fact]
    public void Stops_at_the_root_of_the_drive()
    {
        string root = Path.GetPathRoot(Root)!;

        string folder = InstallLayout.FolderOf(root, Installed());

        Assert.Equal(Path.TrimEndingDirectorySeparator(root), folder);
    }

    // category N/A: malicious — the folder is the running app's own, given by the runtime, never by a user.

    private static System.Func<string, bool> Installed(params string[] folders)
    {
        HashSet<string> files = [];
        foreach (string folder in folders)
        {
            files.Add(Path.Combine(folder, InstallLayout.ClaudeSessionsFileName));
        }
        return files.Contains;
    }
}
