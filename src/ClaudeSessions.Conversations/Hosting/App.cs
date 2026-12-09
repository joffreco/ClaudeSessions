using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Conversations.Views;
using ClaudeSessions.Core.Transcripts.Application;
using Microsoft.Win32;

namespace ClaudeSessions.Conversations.Hosting;

/// <summary>Entry point and composition root: wires the read-only adapters to the window.</summary>
internal sealed class App : Application
{
    private const string FluentTheme = "pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.xaml";

    private readonly SingleInstanceGate _gate;

    private App(SingleInstanceGate gate)
    {
        _gate = gate;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
    }

    /// <summary>Starts the application, brings the running instance to the front, or runs the launch check.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The process exit code.</returns>
    [STAThread]
    public static int Main(string[] args)
    {
        if (LaunchCheck.IsRequested(args))
        {
            return InstallCheck.Run(AppContext.BaseDirectory, Console.Error);
        }
        SingleInstanceGate? gate = SingleInstanceGate.TryAcquire(SingleInstanceGate.Conversations);
        if (gate is null)
        {
            return 0;
        }
        using (gate)
        {
            App app = new(gate);
            return app.Run();
        }
    }

    /// <summary>Builds the object graph and opens the window.</summary>
    /// <param name="e">Startup arguments.</param>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(FluentTheme) });
        ApplyPalette(IsDark());
        AppSettings settings = AppSettingsFile.Load(AppPaths.SettingsFile, WslDefaultDistribution.Read());
        ConversationTabs tabs = new(
            new WorkspaceConversationTabSource(AppPaths.WorkspaceFile),
            new HookFileTabSessionSource(AppPaths.SessionRecordsFolder));
        MainWindow window = new(
            tabs,
            new JsonlTranscriptSource(settings.ProjectsDirectory),
            new SessionCommandPipe(),
            new StatusLineFiles(settings.StatusLinesDirectory),
            new TabStateFile(AppPaths.TabStatesFile),
            new PermissionPromptFiles(AppPaths.SessionRecordsFolder),
            new CompactionSignalFiles(AppPaths.SessionRecordsFolder),
            settings.WindowsPathOf,
            new ConversationLayoutFile(AppPaths.ConversationsPreferencesFile),
            settings.SessionImagesFolder,
            settings);
        window.SetResourceReference(Control.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");
        MainWindow = window;
        window.Show();
        _gate.ListenForActivation(() => Dispatcher.BeginInvoke(() => Activate(window)));
        await window.StartAsync().ConfigureAwait(true);
    }

    // The palette's colors take precedence over the Fluent theme's, being in the application's own resources.
    private void ApplyPalette(bool dark)
    {
        foreach (KeyValuePair<string, uint> entry in Palette.Of(dark))
        {
            uint argb = entry.Value;
            SolidColorBrush brush = new(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
            brush.Freeze();
            Resources[entry.Key] = brush;
        }
    }

    // The app mode of Windows, which the Fluent theme follows too; dark when it cannot be read.
    private static bool IsDark()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is not int light || light == 0;
    }

    private static void Activate(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }
        window.Activate();
    }
}
