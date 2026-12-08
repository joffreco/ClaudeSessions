using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Conversations.Ui;

namespace ClaudeSessions.Conversations.Desktop;

/// <summary>
/// Conversations on a computer. On Windows it reads the files of ClaudeSessions and sends through its pipe, as the
/// WPF app does. With <c>bridge.json</c> and the certificates next to the program, or in the folder that
/// <c>--bridge &lt;folder&gt;</c> names, it goes through the bridge instead, as a phone does, the house's public
/// address read from ipTracker when away. Elsewhere, such as in WSL for development, it reads the WSL files
/// and the workspace of the Windows user, and its commands do not reach ClaudeSessions.
/// </summary>
internal static class Program
{
    /// <summary>Starts the app.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The exit code.</returns>
    [STAThread]
    public static int Main(string[] args)
    {
        // install.ps1 learns, before switching over, whether Windows lets every assembly of this folder load.
        if (LaunchCheck.IsRequested(args))
        {
            return InstallCheck.Run(AppContext.BaseDirectory, Console.Error);
        }
        if (DevelopmentBridge.RunIfAsked(args, LocalRoots()))
        {
            return 0;
        }
        ConversationsApplication.Connect = ConnectionOf(args);
        return AppBuilder.Configure<ConversationsApplication>()
            .UsePlatformDetect()
            .AfterSetup(_ => Snapshot.ArmIfAsked(args))
            .StartWithClassicDesktopLifetime(args);
    }

    private static Func<Task<ConversationServices>> ConnectionOf(string[] args)
    {
        int bridge = Array.IndexOf(args, "--bridge");
        string? folder = bridge >= 0 && args.Length > bridge + 1 ? args[bridge + 1]
            : BridgeSetup.IsIn(AppContext.BaseDirectory) ? AppContext.BaseDirectory
            : null;
        if (folder is not null)
        {
            // The Firebase account and the transcripts read stay with this Windows user, outside the copied folder.
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConversationsAvalonia");
            Directory.CreateDirectory(data);
            return () => BridgeSetup.ConnectAsync(folder, Path.Combine(data, "firebase-refresh-token"), Path.Combine(data, "transcripts"), GoogleSignIn.IdTokenAsync);
        }
        BridgeRoots roots = LocalRoots();
        return () => Task.FromResult(ConversationServices.Local(roots, new SessionCommandPipe()));
    }

    // The files of ClaudeSessions on Windows; in WSL, the WSL files and the workspace of the Windows user.
    private static BridgeRoots LocalRoots()
    {
        if (!OperatingSystem.IsWindows())
        {
            return WslRoots();
        }
        AppSettings settings = AppSettingsFile.Load(AppPaths.SettingsFile, WslDefaultDistribution.Read());
        return new BridgeRoots(settings.ProjectsDirectory, settings.StatusLinesDirectory, AppPaths.SessionRecordsFolder, AppPaths.WorkspaceFile, AppPaths.TabStatesFile);
    }

    // The WSL files of the sessions, and the workspace that ClaudeSessions keeps for the Windows user.
    private static BridgeRoots WslRoots()
    {
        string claude = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        string workspace = Environment.GetEnvironmentVariable("CONVERSATIONS_WORKSPACE")
            ?? Directory.EnumerateDirectories("/mnt/c/Users")
                .Select(user => Path.Combine(user, "AppData", "Local", "ClaudeSessions", "workspace.json"))
                .FirstOrDefault(File.Exists)
            ?? "workspace.json";
        string tabStates = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(workspace))!, "tab-states.json");
        return new BridgeRoots(Path.Combine(claude, "projects"), Path.Combine(claude, "session-status"), Path.Combine(claude, "session-tabs"), workspace, tabStates);
    }
}
