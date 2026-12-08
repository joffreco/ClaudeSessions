using System;
using System.IO;

namespace ClaudeSessions.Adapters;

/// <summary>Where the application keeps its files on Windows.</summary>
public static class AppPaths
{
    /// <summary>Folder of the application data, under %LOCALAPPDATA%.</summary>
    public static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeSessions");

    /// <summary>The saved workspace.</summary>
    public static string WorkspaceFile => Path.Combine(DataFolder, "workspace.json");

    /// <summary>The state of the open tabs, which ClaudeSessions publishes for Conversations.</summary>
    public static string TabStatesFile => Path.Combine(DataFolder, "tab-states.json");

    /// <summary>Where the WSL hook writes the session of each tab and its approval requests.</summary>
    public static string SessionRecordsFolder => Path.Combine(DataFolder, "session-tabs");

    /// <summary>The settings.</summary>
    public static string SettingsFile => Path.Combine(DataFolder, "settings.json");

    /// <summary>The view preferences chosen from the keyboard or the menu: zoom, lines per wheel notch.</summary>
    public static string PreferencesFile => Path.Combine(DataFolder, "preferences.json");

    /// <summary>The zoom of the Conversations window.</summary>
    public static string ConversationsPreferencesFile => Path.Combine(DataFolder, "conversations.json");

    /// <summary>What the user read and ticked in the Consignes app.</summary>
    public static string ConsignesStateFile => Path.Combine(DataFolder, "consignes-state.json");

    /// <summary>The certificates of the bridge to another device.</summary>
    public static string BridgeFolder => Path.Combine(DataFolder, "bridge");

    /// <summary>
    /// The installation folder, which holds ClaudeSessions, Consignes and install-source.json, seen from any of the apps:
    /// Conversations runs from its subfolder. The folder of the running app outside an installation.
    /// </summary>
    public static string InstallFolder => InstallLayout.FolderOf(AppContext.BaseDirectory, File.Exists);

    /// <summary>The ClaudeSessions app, in the installation folder.</summary>
    public static string ClaudeSessionsExecutable => Path.Combine(InstallFolder, InstallLayout.ClaudeSessionsFileName);

    /// <summary>The Consignes app, installed next to ClaudeSessions.</summary>
    public static string ConsignesExecutable => Path.Combine(InstallFolder, "Consignes.exe");
}
