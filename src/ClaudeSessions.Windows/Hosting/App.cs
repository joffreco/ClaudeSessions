using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Adapters.ModelChat;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Application;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Windows.Views;
using Microsoft.Win32;

namespace ClaudeSessions.Windows.Hosting;

/// <summary>Entry point and composition root: wires the adapters to the use cases and the use cases to the windows.</summary>
internal sealed class App : Application, IDisposable
{
    private readonly SingleInstanceGate _gate;
    private KeyboardRouter? _keyboard;
    private WindowCoordinator? _coordinator;
    private SessionRecordWatcher? _records;
    private readonly SessionCommandPipe _commands = new();
    private readonly TabStateFile _tabStates = new(AppPaths.TabStatesFile);
    private BridgeServer? _bridge;
    private HttpModelChat? _modelChat;

    private App(SingleInstanceGate gate)
    {
        _gate = gate;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    /// <summary>Starts the application, brings the running instance to the front, or runs the launch check.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The process exit code.</returns>
    [STAThread]
    public static int Main(string[] args)
    {
        if (LaunchCheck.IsRequested(args))
        {
            return 0;
        }
        SingleInstanceGate? gate = SingleInstanceGate.TryAcquire(SingleInstanceGate.ClaudeSessions);
        if (gate is null)
        {
            return 0;
        }
        using (gate)
        {
            using App app = new(gate);
            return app.Run();
        }
    }

    /// <summary>Builds the object graph and opens the saved windows.</summary>
    /// <param name="e">Startup arguments.</param>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppSettings settings = AppSettingsFile.Load(AppPaths.SettingsFile, WslDefaultDistribution.Read());
        Environment.SetEnvironmentVariable(WslEnvironment.RecordsVariable, AppPaths.SessionRecordsFolder);
        Environment.SetEnvironmentVariable(WslEnvironment.ForwardVariable, WslEnvironment.ForwardRecords(Environment.GetEnvironmentVariable(WslEnvironment.ForwardVariable)));
        HookFileTabSessionSource sessions = new(AppPaths.SessionRecordsFolder);
        WorkspaceService service = new(
            new JsonWorkspaceStore(AppPaths.WorkspaceFile),
            sessions,
            new SessionSynchronizer(sessions, TimeProvider.System, SessionSynchronizer.DefaultTimeout),
            new GuidIdGenerator(),
            TimeProvider.System,
            settings.DefaultCwd);
        _ = AppTheme.Apply(WindowsAppMode.IsDark());
        JsonPreferencesStore preferences = new(AppPaths.PreferencesFile);
        WheelScrollService wheel = new(preferences);
        ZoomService zoom = new(preferences, settings.FontSize);
        WslCommandLine commandLine = new(settings);
        WslTabActivityProbe probe = new(settings.WslExecutable, commandLine);
        IdleSuspensionService sleep = new(preferences, probe, TimeProvider.System);
        OutdatedTabSleep outdated = new(preferences, probe, TimeProvider.System);
        _coordinator = new WindowCoordinator(service, commandLine, settings, zoom, wheel, sleep, outdated, _tabStates);
        _keyboard = new KeyboardRouter(wheel, _coordinator.ClearBadges);
        _coordinator.Start();
        WindowCoordinator coordinator = _coordinator;
        _records = new SessionRecordWatcher(AppPaths.SessionRecordsFolder);
        _records.RecordChanged += tabId => Dispatcher.BeginInvoke(() => coordinator.OnSessionRecordChanged(tabId));
        _records.ApprovalRequested += tabId => Dispatcher.BeginInvoke(() => coordinator.OnApprovalRequested(tabId));
        _gate.ListenForActivation(() => Dispatcher.BeginInvoke(coordinator.Activate));
        // Messages typed in Conversations, and its new windows and tabs, are carried out from here.
        CoordinatorCommands commands = new(Dispatcher, coordinator, new PermissionPromptFiles(AppPaths.SessionRecordsFolder));
        _commands.Listen(commands);
        if (settings.BridgePort > 0)
        {
            if (Uri.TryCreate(settings.ModelChatAddress, UriKind.Absolute, out Uri? modelChat))
            {
                _modelChat = new HttpModelChat(modelChat);
            }
            _bridge = StartBridge(settings, commands, _modelChat);
        }
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    // The bridge to another device; a failure to start leaves the app as it is, with a message.
    private static BridgeServer? StartBridge(AppSettings settings, CoordinatorCommands commands, HttpModelChat? modelChat)
    {
        BridgeCertificates? certificates = null;
        try
        {
            certificates = BridgeCertificates.LoadOrCreate(AppPaths.BridgeFolder);
            BridgeServer bridge = new(
                certificates,
                new BridgeRoots(settings.ProjectsDirectory, settings.StatusLinesDirectory, AppPaths.SessionRecordsFolder, AppPaths.WorkspaceFile, AppPaths.TabStatesFile),
                commands,
                images: new BridgeImages(settings.WindowsPathOf(settings.SessionImagesFolder), settings.SessionImagesFolder),
                modelChat: modelChat);
            bridge.Start(settings.BridgePort);
            return bridge;
        }
        catch (Exception exception) when (exception is SocketException or IOException or UnauthorizedAccessException or CryptographicException)
        {
            certificates?.Dispose();
            MessageBox.Show($"Le pont vers les autres appareils n'a pas démarré sur le port {settings.BridgePort} :\n\n{exception.Message}", "ClaudeSessions", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    private void FollowWindowsMode()
    {
        if (AppTheme.Apply(WindowsAppMode.IsDark()))
        {
            _coordinator?.RepaintTerminals();
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General)
        {
            Dispatcher.BeginInvoke(FollowWindowsMode);
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.RemoteConnect or SessionSwitchReason.ConsoleConnect && _coordinator is WindowCoordinator coordinator)
        {
            Dispatcher.BeginInvoke(coordinator.RedrawAfterReconnect);
        }
    }

    /// <summary>Saves synchronously when Windows ends the session; WPF shuts down right after this returns.</summary>
    /// <param name="e">The session-ending event.</param>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _coordinator?.OnSessionEnding();
        base.OnSessionEnding(e);
    }

    /// <summary>
    /// Stops the keyboard routing, the session switch and theme listening, the watching of the hook records, the
    /// command channel and the bridge, and publishes no tab state anymore, since no session runs from here.
    /// </summary>
    public void Dispose()
    {
        _commands.Dispose();
        _bridge?.Dispose();
        _modelChat?.Dispose();
        _tabStates.Publish(new Dictionary<TabId, TabState>());
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _keyboard?.Dispose();
        _records?.Dispose();
    }
}
