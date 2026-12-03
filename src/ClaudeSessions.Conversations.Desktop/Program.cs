using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Avalonia;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Conversations.Ui;

namespace ClaudeSessions.Conversations.Desktop;

/// <summary>
/// Conversations on a computer. On Windows it reads the files of ClaudeSessions and sends through its pipe, as the
/// WPF app does. <c>--bridge &lt;host&gt; &lt;port&gt; &lt;folder&gt;</c> goes through the bridge instead, with the
/// certificates of a folder, as a phone does. Elsewhere, such as in WSL for development, it reads the WSL files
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
        if (bridge >= 0 && args.Length > bridge + 3)
        {
            return () => BridgeAsync(args[bridge + 1], int.Parse(args[bridge + 2], System.Globalization.CultureInfo.InvariantCulture), args[bridge + 3]);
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

    private static async Task<ConversationServices> BridgeAsync(string host, int port, string folder)
    {
        X509Certificate2 device = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(folder, BridgeCertificates.DeviceFile), null);
        X509Certificate2 authority = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(folder, BridgeCertificates.AuthorityFile));
        BridgeConnection connection = new(host, port, device, authority);
        BridgeRoots roots = await connection.HelloAsync().ConfigureAwait(false);
        return ConversationServices.Remote(connection, roots);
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
