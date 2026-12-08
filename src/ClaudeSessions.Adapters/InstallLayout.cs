using System;
using System.IO;

namespace ClaudeSessions.Adapters;

/// <summary>
/// The layout of the installed apps: ClaudeSessions and Consignes in the installation folder, Conversations in its
/// own subfolder, <see cref="ConversationsFolderName"/>, so that it can be replaced while the others run.
/// </summary>
public static class InstallLayout
{
    /// <summary>The subfolder of the installation folder that holds Conversations and its own copy of its assemblies.</summary>
    public const string ConversationsFolderName = "Conversations";

    /// <summary>The executable that marks the installation folder.</summary>
    public const string ClaudeSessionsFileName = "ClaudeSessions.exe";

    /// <summary>
    /// Finds the installation folder from the folder of the running app: that folder when it holds ClaudeSessions,
    /// its parent when the parent does (Conversations in its subfolder), else that folder (a run from a build folder).
    /// </summary>
    /// <param name="baseDirectory">The folder of the running app, with or without a trailing separator.</param>
    /// <param name="exists">Tells whether a file exists.</param>
    /// <returns>The installation folder, without a trailing separator.</returns>
    public static string FolderOf(string baseDirectory, Func<string, bool> exists)
    {
        string folder = Path.TrimEndingDirectorySeparator(baseDirectory);
        if (exists(Path.Combine(folder, ClaudeSessionsFileName)))
        {
            return folder;
        }
        string? parent = Path.GetDirectoryName(folder);
        return parent is not null && exists(Path.Combine(parent, ClaudeSessionsFileName)) ? parent : folder;
    }
}
