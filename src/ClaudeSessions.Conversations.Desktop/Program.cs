using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Adapters.Consignes;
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
            .AfterSetup(_ =>
            {
                ConversationsApplication.WindowIcon = AppIcon();
                Snapshot.ArmIfAsked(args);
            })
            .StartWithClassicDesktopLifetime(args);
    }

    // The icon the program carries, that of the WPF app, for the window and the taskbar.
    private static WindowIcon? AppIcon()
    {
        using Stream? icon = typeof(Program).Assembly.GetManifestResourceStream("Conversations.ico");
        return icon is null ? null : new WindowIcon(icon);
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
            return async () => OnThisComputer(await BridgeSetup.ConnectAsync(folder, Path.Combine(data, "firebase-refresh-token"), Path.Combine(data, "transcripts"), GoogleSignIn.IdTokenAsync).ConfigureAwait(false));
        }
        BridgeRoots roots = LocalRoots();
        return () => Task.FromResult(OnThisComputer(OnWindows(ConversationServices.Local(roots, new SessionCommandPipe()))));
    }

    // What a computer adds to the services, through the bridge or not: the window's zoom and list width kept between
    // runs, and Windows' voice typing.
    private static ConversationServices OnThisComputer(ConversationServices services)
    {
        return services with
        {
            Layout = new ConversationLayoutFile(AppPaths.ConversationsPreferencesFile),
            VoiceTyping = OperatingSystem.IsWindows() ? new WindowsVoiceTyping() : null,
        };
    }

    // On Windows, next to ClaudeSessions: the images of a message go to the folder the sessions read, as the bridge
    // saves a phone's, a tab's folder opens in the Explorer, and the consignes are those the Consignes app shows.
    // Elsewhere, as in WSL for development, only the consignes, read from WSL, with a reading state of their own.
    private static ConversationServices OnWindows(ConversationServices services)
    {
        if (!OperatingSystem.IsWindows())
        {
            string consignes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "consignes");
            return services with { Consignes = new ConsigneDesk(new FolderConsigneSource(consignes), new JsonReadingStateStore(Path.Combine(Path.GetTempPath(), "conversations-consignes-state.json"))) };
        }
        AppSettings settings = AppSettingsFile.Load(AppPaths.SettingsFile, WslDefaultDistribution.Read());
        return services with
        {
            Images = new LocalImageDrop(new BridgeImages(settings.WindowsPathOf(settings.SessionImagesFolder), settings.SessionImagesFolder)),
            WindowsPathOf = settings.WindowsPathOf,
            Consignes = new ConsigneDesk(new FolderConsigneSource(settings.ConsignesDirectory), new JsonReadingStateStore(AppPaths.ConsignesStateFile)),
        };
    }

    // The files of ClaudeSessions on Windows; in WSL, the WSL files and the workspace of the Windows user.
    private static BridgeRoots LocalRoots()
    {
        if (!OperatingSystem.IsWindows())
        {
            return WslRoots();
        }
        AppSettings settings = AppSettingsFile.Load(AppPaths.SettingsFile, WslDefaultDistribution.Read());
        return new BridgeRoots(settings.ProjectsDirectory, settings.StatusLinesDirectory, AppPaths.SessionRecordsFolder, AppPaths.WorkspaceFile, AppPaths.TabStatesFile, settings.OllamaChatsDirectory, settings.BenchDirectory);
    }

    // The WSL files of the sessions, and the workspace that ClaudeSessions keeps for the Windows user.
    private static BridgeRoots WslRoots()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string claude = Path.Combine(home, ".claude");
        string workspace = Environment.GetEnvironmentVariable("CONVERSATIONS_WORKSPACE")
            ?? Directory.EnumerateDirectories("/mnt/c/Users")
                .Select(user => Path.Combine(user, "AppData", "Local", "ClaudeSessions", "workspace.json"))
                .FirstOrDefault(File.Exists)
            ?? "workspace.json";
        string tabStates = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(workspace))!, "tab-states.json");
        return new BridgeRoots(Path.Combine(claude, "projects"), Path.Combine(claude, "session-status"), Path.Combine(claude, "session-tabs"), workspace, tabStates, Path.Combine(home, "ministral", ".conversations"), Path.Combine(home, ".local", "share", "ollama-ask"));
    }
}
