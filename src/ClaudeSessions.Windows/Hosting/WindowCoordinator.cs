using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Consignes;
using ClaudeSessions.Core.Application;
using ClaudeSessions.Core.Application.Dto;
using ClaudeSessions.Core.Consignes.Application;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Interfaces;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;
using ClaudeSessions.Terminal;
using ClaudeSessions.Windows.Views;

namespace ClaudeSessions.Windows.Hosting;

/// <summary>
/// Drives the windows from the use cases: opens the views, applies what each action leads to, follows
/// the sessions every 30 seconds, and runs the ordered shutdown. It tells the lifecycle service which
/// tabs the user sees, and hands each change of a tab's run to the window that shows it.
/// </summary>
internal sealed class WindowCoordinator : ITabVisibility
{
    private static readonly TimeSpan SynchronizationPeriod = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ReconnectRedrawDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan WakeDelay = TimeSpan.FromSeconds(1);
    private const int MaxSuggestedFolders = 40;

    private readonly WorkspaceService _service;
    private readonly TerminalHost _host;
    private readonly AppSettings _settings;
    private readonly ZoomService _zoom;
    private readonly WheelScrollService _wheel;
    private readonly IdleSuspensionService _sleep;
    private readonly OutdatedTabSleep _outdated;
    private readonly LocalModelSwitch _localModel;
    private readonly ITabStatePublisher _tabStates;
    private readonly Dictionary<WindowId, SessionWindowView> _views = [];
    private readonly DispatcherTimer _timer;
    // How full the context of each session is, read off the UI thread from its status line's input and published
    // with the tab states, for the orange dot of Conversations.
    private static readonly TimeSpan ContextPeriod = TimeSpan.FromSeconds(10);
    private readonly IContextUsage _contextUsage;
    private readonly DispatcherTimer _contextTimer;
    private Dictionary<SessionId, int> _contexts = [];
    // The prompt Claude Code suggests in each waiting tab's field, read off its screen, published with the tab states.
    private static readonly TimeSpan SuggestionPeriod = TimeSpan.FromSeconds(2);
    private readonly PromptSuggestions _suggestions = new();
    private readonly DispatcherTimer _suggestionTimer;
    private bool _readingContexts;
    private bool _synchronizing;
    private bool _updating;
    // Where the update asked from a Conversations stands, the yes being asked there rather than here.
    private UpdateStatus _remoteUpdate = UpdateStatus.Of(UpdateState.Idle);
    private bool _waking;

    /// <summary>Creates the coordinator.</summary>
    /// <param name="service">The use cases.</param>
    /// <param name="commandLine">Builds the command line of a tab.</param>
    /// <param name="settings">Settings of the application.</param>
    /// <param name="zoom">Font size of the terminals.</param>
    /// <param name="wheel">Lines per wheel notch.</param>
    /// <param name="sleep">Picks the idle tabs to put to sleep.</param>
    /// <param name="outdated">Picks the tabs on an older Claude Code to put to sleep.</param>
    /// <param name="localModel">Whether this computer runs a local model, whose tabs the menu then offers.</param>
    /// <param name="tabStates">Where the state of the tabs is published for Conversations.</param>
    /// <param name="contextUsage">How full the context of each session is.</param>
    public WindowCoordinator(WorkspaceService service, WslCommandLine commandLine, AppSettings settings, ZoomService zoom, WheelScrollService wheel, IdleSuspensionService sleep, OutdatedTabSleep outdated, LocalModelSwitch localModel, ITabStatePublisher tabStates, IContextUsage contextUsage)
    {
        _service = service;
        _localModel = localModel;
        _tabStates = tabStates;
        _host = new TerminalHost(commandLine);
        _settings = settings;
        _zoom = zoom;
        _wheel = wheel;
        _sleep = sleep;
        _outdated = outdated;
        Lifecycle = new TabLifecycleService(_host, this, service, sleep, outdated, TimeProvider.System);
        Lifecycle.RunChanged += OnRunChanged;
        _timer = new DispatcherTimer { Interval = SynchronizationPeriod };
        _timer.Tick += async (_, _) => await SynchronizeAndSaveAsync().ConfigureAwait(true);
        _contextUsage = contextUsage;
        _contextTimer = new DispatcherTimer { Interval = ContextPeriod };
        _contextTimer.Tick += async (_, _) => await ReadContextsAsync().ConfigureAwait(true);
        _suggestionTimer = new DispatcherTimer { Interval = SuggestionPeriod };
        _suggestionTimer.Tick += (_, _) => ReadSuggestions();
    }

    /// <summary>Gets the prompt Claude Code suggests in a tab's empty field, which only a waiting tab has.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="mark">What the tab does now.</param>
    /// <returns>The suggestion; null when it works or shows none.</returns>
    public string? SuggestionOf(TabId tabId, TabMark mark)
    {
        return _suggestions.Shown(tabId, mark);
    }

    // Reads the suggestion on the screen of every waiting tab, then publishes the states again when one changed.
    private void ReadSuggestions()
    {
        Dictionary<TabId, string?> read = [];
        foreach (KeyValuePair<TabId, string?> suggestion in _views.Values.SelectMany(view => view.ReadSuggestions()))
        {
            read[suggestion.Key] = suggestion.Value;
        }
        _suggestions.Keep(_views.Values.SelectMany(view => view.Model.Tabs).Select(tab => tab.Id).ToHashSet());
        if (_suggestions.Update(read))
        {
            PublishTabStates();
        }
    }

    /// <summary>Gets the share of the context window a session used when last read; null when unknown.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The percentage.</returns>
    public int? ContextPercentOf(SessionId session)
    {
        return _contexts.TryGetValue(session, out int percent) ? percent : null;
    }

    // Reads the context of every open tab's session, then publishes the states again when a figure changed.
    private async Task ReadContextsAsync()
    {
        if (_readingContexts)
        {
            return;
        }
        _readingContexts = true;
        try
        {
            SessionId[] sessions = [.. _views.Values.SelectMany(view => view.Model.Tabs).Select(tab => tab.SessionId).Distinct()];
            Dictionary<SessionId, int> read = await Task.Run(() =>
            {
                Dictionary<SessionId, int> found = [];
                foreach (SessionId session in sessions)
                {
                    if (_contextUsage.ContextPercentOf(session) is int percent)
                    {
                        found[session] = percent;
                    }
                }
                return found;
            }).ConfigureAwait(true);
            bool changed = read.Count != _contexts.Count || read.Any(pair => !_contexts.TryGetValue(pair.Key, out int before) || before != pair.Value);
            _contexts = read;
            if (changed)
            {
                PublishTabStates();
            }
        }
        finally
        {
            _readingContexts = false;
        }
    }

    /// <summary>WSL directory of the first tab of a new window.</summary>
    public string DefaultCwd => _service.DefaultCwd;

    /// <summary>Whether the session process of each tab exists, and what the sessions signal.</summary>
    public TabLifecycleService Lifecycle { get; }

    /// <summary>Opens the saved windows and starts following the sessions.</summary>
    public void Start()
    {
        foreach (SessionWindow window in _service.Load())
        {
            Show(window);
        }
        _timer.Start();
        _contextTimer.Start();
        _suggestionTimer.Start();
        _ = ReadContextsAsync();
    }

    /// <summary>Brings the first open window to the front, for a second launch of the application.</summary>
    public void Activate()
    {
        _views.Values.FirstOrDefault()?.BringToFront();
    }

    /// <summary>Starts the Consignes app installed next to this one; a running one comes to the front.</summary>
    /// <param name="view">Window the menu was opened from, owner of the error message.</param>
    public static void OpenConsignes(SessionWindowView view)
    {
        string? failure = null;
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(AppPaths.ConsignesExecutable) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
            failure = process is null ? "Consignes.exe n'a pas démarré." : null;
        }
        catch (Win32Exception exception)
        {
            failure = $"Consignes.exe n'a pas pu démarrer : {exception.Message}";
        }
        if (failure is not null)
        {
            MessageBox.Show(view, failure, "Consignes", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Counts the unread consignes, off the UI thread.</summary>
    /// <returns>How many consignes the user has not opened since their last version.</returns>
    public Task<int> CountUnreadConsignesAsync()
    {
        string folder = _settings.ConsignesDirectory;
        return Task.Run(() => UnreadConsignes.Count(new FolderConsigneSource(folder), new JsonReadingStateStore(AppPaths.ConsignesStateFile)));
    }

    /// <summary>
    /// Checks for updates in the WSL repository the app was installed from: pulls and compares its commit
    /// with the running one. When they differ and the update is confirmed, publishes while everything
    /// keeps running, then quits and lets install.ps1 replace and restart the app. Every window closes
    /// with the app and comes back with it.
    /// </summary>
    /// <param name="view">Window the check was asked from, owner of the messages.</param>
    public void Update(SessionWindowView view)
    {
        _ = UpdateAsync(view);
    }

    /// <summary>Starts the update asked from Conversations, from the first open window, brought to the front to ask its questions.</summary>
    /// <returns>Done once started, or NoSuchWindow when no window is open.</returns>
    public WindowOutcome UpdateFromConversations()
    {
        if (_views.Values.FirstOrDefault() is not SessionWindowView view)
        {
            return WindowOutcome.NoSuchWindow;
        }
        view.BringToFront();
        Update(view);
        return WindowOutcome.Done;
    }

    /// <summary>
    /// Starts checking for an update asked from a Conversations, perhaps on another device: nothing is asked here,
    /// the Conversations follows the check and asks the user, then calls <see cref="ApplyUpdateRemotely"/>.
    /// </summary>
    /// <returns>Where the update stands.</returns>
    public UpdateStatus CheckUpdateRemotely()
    {
        if (_updating)
        {
            return _remoteUpdate.State is UpdateState.Checking or UpdateState.Building or UpdateState.Installing
                ? _remoteUpdate
                : UpdateStatus.Of(UpdateState.Failed, "Une mise à jour est déjà en cours dans ClaudeSessions, sur le PC.");
        }
        _remoteUpdate = UpdateStatus.Of(UpdateState.Checking);
        _ = CheckRemotelyAsync();
        return _remoteUpdate;
    }

    /// <summary>Tells where the update asked from a Conversations stands.</summary>
    /// <returns>Where it stands.</returns>
    public UpdateStatus RemoteUpdateStatus() => _remoteUpdate;

    /// <summary>Installs the version a remote check found, once the user said yes in Conversations.</summary>
    /// <param name="head">The commit the user agreed to.</param>
    /// <param name="target">Every app, or Conversations alone, which ClaudeSessions outlives.</param>
    /// <returns>Where the update stands; unchanged when no check found that commit.</returns>
    public UpdateStatus ApplyUpdateRemotely(string head, UpdateTarget target)
    {
        if (_updating || _remoteUpdate.State != UpdateState.Available || !string.Equals(_remoteUpdate.Head, head, StringComparison.OrdinalIgnoreCase))
        {
            return _remoteUpdate;
        }
        _remoteUpdate = _remoteUpdate with { State = UpdateState.Building };
        _ = ApplyRemotelyAsync(target);
        return _remoteUpdate;
    }

    private async Task CheckRemotelyAsync()
    {
        if (SelfUpdater.Source is not InstallSource source)
        {
            _remoteUpdate = UpdateStatus.Of(UpdateState.NotFromRepo, "Cette installation ne vient pas d'un dépôt WSL : relancez install.ps1 depuis le dépôt, sur le PC.");
            return;
        }
        _updating = true;
        try
        {
            (UpdateCheck? check, string failure) = await SelfUpdater.CheckAsync(_settings.WslExecutable, source).ConfigureAwait(true);
            _remoteUpdate = check is null ? UpdateStatus.Of(UpdateState.Failed, failure)
                : check.IsInstalled(SelfUpdater.InstalledRevision) ? UpdateStatus.Of(UpdateState.UpToDate) with { Head = check.Head }
                : new UpdateStatus(UpdateState.Available, check.Head, check.Changes, check.UncommittedFiles, [.. _views.Values.SelectMany(window => window.BusyTabTitles)], "");
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task ApplyRemotelyAsync(UpdateTarget target)
    {
        if (SelfUpdater.Source is not InstallSource source)
        {
            _remoteUpdate = UpdateStatus.Of(UpdateState.NotFromRepo);
            return;
        }
        _updating = true;
        try
        {
            bool alone = target == UpdateTarget.Conversations;
            WslRun build = await SelfUpdater.PublishAsync(_settings.WslExecutable, source, conversationsOnly: alone).ConfigureAwait(true);
            if (!build.Succeeded)
            {
                _remoteUpdate = UpdateStatus.Of(UpdateState.Failed, "La compilation a échoué ; les apps gardent leur version.\n\n" + build.Tail);
                return;
            }
            // Conversations alone: the installer closes it and starts it again, without waiting for this app to quit.
            if (SelfUpdater.StartInstaller(source, alone ? "Conversations" : "ClaudeSessions", conversationsOnly: alone, waitForExit: !alone) is string error)
            {
                _remoteUpdate = UpdateStatus.Of(UpdateState.Failed, "L'installeur n'a pas démarré ; les apps gardent leur version.\n\n" + error);
                return;
            }
            _remoteUpdate = _remoteUpdate with { State = UpdateState.Installing };
            if (alone)
            {
                return;
            }
            // A moment for the Conversations to read that the installer started, before the app goes.
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(true);
            Quit();
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task UpdateAsync(SessionWindowView view)
    {
        if (_updating || _service.IsShuttingDown)
        {
            return;
        }
        InstallSource? source = SelfUpdater.Source;
        if (source is null)
        {
            Inform(view, "Cette installation ne vient pas d'un dépôt WSL. Relancez install.ps1 depuis le dépôt pour activer la mise à jour.", MessageBoxImage.Information);
            return;
        }
        _updating = true;
        try
        {
            UpdateProgress checking = UpdateProgress.Open(view, $"Vérification des mises à jour : git pull dans {source.RepoPath}…");
            (UpdateCheck? check, string failure) result;
            try
            {
                result = await SelfUpdater.CheckAsync(_settings.WslExecutable, source).ConfigureAwait(true);
            }
            finally
            {
                checking.Close();
            }
            if (result.check is not UpdateCheck check)
            {
                Inform(view, "La vérification a échoué ; l'app continue avec la version actuelle.\n\n" + result.failure, MessageBoxImage.Error);
                return;
            }
            if (check.IsInstalled(SelfUpdater.InstalledRevision))
            {
                Inform(view, $"Claude Sessions est à jour (commit {check.Head[..7]}).", MessageBoxImage.Information);
                return;
            }
            if (!Confirm(view, UpdateQuestion(check)))
            {
                return;
            }
            UpdateProgress building = UpdateProgress.Open(view, "Compilation de la nouvelle version…");
            WslRun build;
            try
            {
                build = await SelfUpdater.PublishAsync(_settings.WslExecutable, source).ConfigureAwait(true);
            }
            finally
            {
                building.Close();
            }
            if (!build.Succeeded)
            {
                Inform(view, "La compilation a échoué ; l'app continue avec la version actuelle.\n\n" + build.Tail, MessageBoxImage.Error);
                return;
            }
            if (SelfUpdater.StartInstaller(source, "ClaudeSessions", waitForExit: true) is string error)
            {
                Inform(view, "L'installeur n'a pas démarré ; l'app continue avec la version actuelle.\n\n" + error, MessageBoxImage.Error);
                return;
            }
            Quit();
        }
        finally
        {
            _updating = false;
        }
    }

    private string UpdateQuestion(UpdateCheck check)
    {
        string changes = check.Changes.Count > 0
            ? "Une nouvelle version est disponible :\n\n" + SelfUpdater.BulletList(check.Changes)
            : $"Une autre version est disponible (commit {check.Head[..7]}).";
        if (check.HasUncommittedFiles)
        {
            changes += $"\n\nLe dépôt a {check.UncommittedFiles} fichier(s) modifié(s) non commité(s) : la mise à jour les installe aussi.";
        }
        List<string> busy = _views.Values.SelectMany(window => window.BusyTabTitles).ToList();
        string warning = busy.Count > 0
            ? "\n\nCes sessions travaillent encore et leur tour sera interrompu :\n\n" + SelfUpdater.BulletList(busy)
            : "";
        return changes + warning + "\n\nMettre à jour maintenant ? L'app compilera la nouvelle version, se fermera, puis se relancera avec toutes ses fenêtres.";
    }

    private static void Inform(Window owner, string text, MessageBoxImage image)
    {
        if (owner.IsLoaded)
        {
            MessageBox.Show(owner, text, "Mise à jour", MessageBoxButton.OK, image);
        }
        else
        {
            MessageBox.Show(text, "Mise à jour", MessageBoxButton.OK, image);
        }
    }

    private static bool Confirm(Window owner, string text)
    {
        MessageBoxResult answer = owner.IsLoaded
            ? MessageBox.Show(owner, text, "Mise à jour", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(text, "Mise à jour", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }

    /// <summary>
    /// Repaints every session once the display is back after a remote desktop or console reconnection,
    /// which leaves the terminal controls black. Waits a moment so the display is ready first.
    /// </summary>
    public void RedrawAfterReconnect()
    {
        DispatcherTimer delay = new() { Interval = ReconnectRedrawDelay };
        delay.Tick += (_, _) =>
        {
            delay.Stop();
            foreach (SessionWindowView view in _views.Values)
            {
                view.RedrawAll();
            }
        };
        delay.Start();
    }

    /// <summary>Lists the tabs of every open window, then shows the one chosen, in front.</summary>
    /// <param name="view">Window the list is asked from; its tabs come first among equals.</param>
    public void OpenTabSwitcher(SessionWindowView view)
    {
        List<TabSwitchEntry> entries = _views.Values
            .OrderByDescending(other => ReferenceEquals(other, view))
            .SelectMany(other => other.SwitchEntries)
            .ToList();
        if (TabSwitcher.Ask(view, entries) is not TabId chosen)
        {
            return;
        }
        SessionWindowView? target = _views.Values.FirstOrDefault(other => other.Model.FindTab(chosen) is not null);
        if (target is not null)
        {
            SelectTab(target, chosen);
            target.BringToFront();
        }
    }

    /// <summary>Follows the new session of a tab as soon as the hook records it, and saves it.</summary>
    /// <param name="tabId">The tab.</param>
    public void OnSessionRecordChanged(TabId tabId)
    {
        _ = FollowRecordAsync(tabId);
    }

    /// <summary>Types a message sent from Conversations into a tab's session and submits it.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="text">The message.</param>
    /// <returns>What became of it.</returns>
    public async Task<PromptOutcome> SubmitPromptAsync(TabId tabId, string text)
    {
        SessionWindowView? view = _views.Values.FirstOrDefault(candidate => candidate.Model.FindTab(tabId) is not null);
        if (view is null)
        {
            return PromptOutcome.NoSuchTab;
        }
        PromptOutcome outcome = await view.SubmitPromptAsync(tabId, text).ConfigureAwait(true);
        if (outcome != PromptOutcome.Sent || !SlashCommands.OpensMenu(text))
        {
            return outcome;
        }
        // The menu of /usage and the like is drawn in the terminal: Conversations shows its screen, to answer it there.
        return PromptOutcome.SentToMenu;
    }

    /// <summary>Tells whether an open window holds a tab.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when a window holds it.</returns>
    public bool HasTab(TabId tabId)
    {
        return _views.Values.Any(view => view.Model.FindTab(tabId) is not null);
    }

    /// <summary>Approves the plan a tab's session shows, asked by Conversations, without showing the tab.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="autoMode">True for « Yes, and use auto mode », false for « Yes, manually approve edits ».</param>
    /// <returns>What became of it.</returns>
    public AnswerOutcome ApprovePlan(TabId tabId, bool autoMode)
    {
        SessionWindowView? view = _views.Values.FirstOrDefault(candidate => candidate.Model.FindTab(tabId) is not null);
        return view?.ApprovePlan(tabId, autoMode) ?? AnswerOutcome.NoSuchTab;
    }

    /// <summary>Presses a key in a tab's terminal, asked by Conversations, without showing it.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="key">The key.</param>
    /// <returns>What became of it.</returns>
    public PromptOutcome SendKey(TabId tabId, SessionKey key)
    {
        SessionWindowView? view = _views.Values.FirstOrDefault(candidate => candidate.Model.FindTab(tabId) is not null);
        // A program that stops on Ctrl+C would only get Escape on its next line.
        if (key == SessionKey.Escape && view?.Model.FindTab(tabId) is SessionTab tab && TabKindTraits.Of(tab.Kind).StopsWithInterrupt)
        {
            key = SessionKey.Interrupt;
        }
        return view?.SendKey(tabId, key) ?? PromptOutcome.NoSuchTab;
    }

    /// <summary>Reads what a tab's terminal shows, asked by Conversations.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>The screen, or null when no window holds the tab or its session does not run.</returns>
    public TerminalView? ReadScreen(TabId tabId)
    {
        return _views.Values.FirstOrDefault(candidate => candidate.Model.FindTab(tabId) is not null)?.ReadScreen(tabId);
    }

    /// <summary>Types characters in a tab's terminal, without Enter, asked by Conversations, without showing it.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="text">The characters.</param>
    /// <returns>What became of them.</returns>
    public PromptOutcome Type(TabId tabId, string text)
    {
        SessionWindowView? view = _views.Values.FirstOrDefault(candidate => candidate.Model.FindTab(tabId) is not null);
        return view?.Type(tabId, text) ?? PromptOutcome.NoSuchTab;
    }

    /// <summary>Takes a tab's session back to before one of the user's messages, asked by Conversations, without showing it.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="prompt">The text of the message.</param>
    /// <param name="steps">How far up the menu's list the message sits.</param>
    /// <param name="mode">What to restore.</param>
    /// <returns>What became of the rewind; NotSupported, with nothing typed, when the tab's program cannot rewind.</returns>
    public Task<RewindOutcome> RewindAsync(TabId tabId, string prompt, int steps, RewindMode mode)
    {
        SessionWindowView? view = _views.Values.FirstOrDefault(candidate => candidate.Model.FindTab(tabId) is not null);
        if (view?.Model.FindTab(tabId) is not SessionTab tab)
        {
            return Task.FromResult(RewindOutcome.NoSuchTab);
        }
        return TabKindTraits.Of(tab.Kind).CanRewind
            ? view.RewindAsync(tabId, prompt, steps, mode)
            : Task.FromResult(RewindOutcome.NotSupported);
    }

    /// <summary>Selects a tab and brings its window to the front, asked by Conversations; a tab asleep wakes.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>Done, or NoSuchWindow when no open window holds the tab.</returns>
    public WindowOutcome ShowTab(TabId tabId)
    {
        SessionWindowView? view = _views.Values.FirstOrDefault(candidate => candidate.Model.FindTab(tabId) is not null);
        if (view is null)
        {
            return WindowOutcome.NoSuchWindow;
        }
        SelectTab(view, tabId);
        view.BringToFront();
        return WindowOutcome.Done;
    }

    /// <summary>Opens a new tab of a kind in a window, asked by Conversations, as <see cref="NewTab(SessionWindowView, TabKind)"/> does.</summary>
    /// <param name="windowId">The window.</param>
    /// <param name="kind">What runs in the tab.</param>
    /// <returns>Done, or NoSuchWindow when no open window has this id.</returns>
    public WindowOutcome NewTabIn(WindowId windowId, TabKind kind = TabKind.Claude)
    {
        if (!_views.TryGetValue(windowId, out SessionWindowView? view))
        {
            return WindowOutcome.NoSuchWindow;
        }
        NewTab(view, kind);
        return WindowOutcome.Done;
    }

    /// <summary>Names an open window for Conversations, or takes its name away.</summary>
    /// <param name="windowId">The window.</param>
    /// <param name="name">The name as typed.</param>
    /// <returns>Done, or NoSuchWindow when no open window has this id.</returns>
    public WindowOutcome RenameWindow(WindowId windowId, string? name)
    {
        return _service.RenameWindow(windowId, name) ? WindowOutcome.Done : WindowOutcome.NoSuchWindow;
    }

    /// <summary>Signals the approval a session asks for.</summary>
    /// <param name="tabId">The tab.</param>
    public void OnApprovalRequested(TabId tabId)
    {
        if (ViewOf(tabId) is SessionWindowView view)
        {
            view.ShowApprovalRequest(Lifecycle.OnApprovalRequested(tabId, view.IsWatched(tabId)));
        }
    }

    /// <summary>Records that the user looks at a tab in Conversations, which clears its color everywhere.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>Done, or NoSuchWindow when no open window holds the tab.</returns>
    public WindowOutcome MarkSeen(TabId tabId)
    {
        SessionWindowView? view = _views.Values.FirstOrDefault(candidate => candidate.Model.FindTab(tabId) is not null);
        if (view is null)
        {
            return WindowOutcome.NoSuchWindow;
        }
        view.MarkSeenElsewhere(tabId);
        return WindowOutcome.Done;
    }

    /// <summary>
    /// Publishes the state of every tab of the open windows, as they paint them, so that every Conversations
    /// paints the same; the file is written only when a state changed.
    /// </summary>
    public void PublishTabStates()
    {
        Dictionary<TabId, TabState> states = [];
        foreach (KeyValuePair<TabId, TabState> state in _views.Values.SelectMany(view => view.TabStates))
        {
            states[state.Key] = state.Value;
        }
        _tabStates.Publish(states);
    }

    private async Task FollowRecordAsync(TabId tabId)
    {
        if (_service.IsShuttingDown)
        {
            return;
        }
        await _service.SynchronizeAsync([tabId]).ConfigureAwait(true);
        _service.Save();
    }

    /// <summary>
    /// Removes the taskbar badge of every window, because the user just came back to the app. With
    /// grouped taskbar buttons the windows share one icon, so clearing one window could leave it badged.
    /// </summary>
    public void ClearBadges()
    {
        foreach (SessionWindowView view in _views.Values)
        {
            view.ClearBadge();
        }
    }

    /// <summary>Creates the terminal of a tab, with the configured font at the current zoom, and follows the tab, dormant.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="kind">The program the tab runs, whose screen the terminal reads.</param>
    /// <returns>A terminal that runs nothing yet.</returns>
    public TabTerminal CreateTerminal(TabId tabId, TabKind kind)
    {
        TabTerminal terminal = new(_settings.FontFamily, _zoom.Size, () => AppTheme.IsDark, ChromePalette.SelectedTab, SessionScreenReaders.Of(kind), TabKindTraits.Of(kind).CanRefuseFilledField);
        _host.Attach(tabId, terminal);
        Lifecycle.Register(tabId);
        return terminal;
    }

    /// <inheritdoc />
    public TabVisibility VisibilityOf(TabId tabId)
    {
        return ViewOf(tabId)?.VisibilityOf(tabId) ?? TabVisibility.Hidden;
    }

    /// <summary>Lines scrolled per wheel notch, or null when the Windows setting applies.</summary>
    public int? WheelLines => _wheel.LinesPerNotch;

    /// <summary>Chooses the lines scrolled per wheel notch, in every window.</summary>
    /// <param name="lines">Lines per notch, or null to follow the Windows setting.</param>
    public void SetWheelLines(int? lines)
    {
        _wheel.SetLinesPerNotch(lines);
    }

    /// <summary>Hours of inactivity before a tab sleeps, or null when tabs never sleep.</summary>
    public int? HoursBeforeSleep => _sleep.HoursBeforeSleep;

    /// <summary>Chooses the hours of inactivity before a tab sleeps, in every window.</summary>
    /// <param name="hours">Hours, or null so that tabs never sleep.</param>
    public void SetHoursBeforeSleep(int? hours)
    {
        _sleep.SetHoursBeforeSleep(hours);
    }

    /// <summary>True when the quiet tabs on an older Claude Code than the installed one are put to sleep.</summary>
    public bool OutdatedSleepEnabled => _outdated.IsEnabled;

    /// <summary>Turns on or off the sleep of the tabs on an older Claude Code, in every window.</summary>
    /// <param name="enabled">True to put them to sleep.</param>
    public void SetOutdatedSleep(bool enabled)
    {
        _outdated.SetEnabled(enabled);
    }

    /// <summary>True when this computer runs a local model, whose tabs the menu then offers to open.</summary>
    public bool LocalModelEnabled => _localModel.IsEnabled;

    /// <summary>Says whether this computer runs a local model; the tabs already open stay as they are.</summary>
    /// <param name="enabled">True when it does.</param>
    public void SetLocalModel(bool enabled)
    {
        _localModel.SetEnabled(enabled);
    }

    /// <summary>Zooms the terminals of every window, the closed ones included once reopened.</summary>
    /// <param name="command">ZoomIn, ZoomOut or ResetZoom.</param>
    public void Zoom(AppCommand command)
    {
        bool changed = command switch
        {
            AppCommand.ZoomIn => _zoom.ZoomIn(),
            AppCommand.ZoomOut => _zoom.ZoomOut(),
            _ => _zoom.Reset(),
        };
        if (!changed)
        {
            return;
        }
        foreach (SessionWindowView view in _views.Values)
        {
            view.SetFontSize(_zoom.Size);
        }
    }

    /// <summary>Repaints the terminals of every window in the theme of the mode in force.</summary>
    public void RepaintTerminals()
    {
        foreach (SessionWindowView view in _views.Values)
        {
            view.RepaintTerminals();
        }
    }

    /// <summary>Windows put aside, for the menu.</summary>
    /// <returns>The closed windows.</returns>
    public IEnumerable<SessionWindow> ClosedWindows()
    {
        return _service.Workspace.ClosedWindows.ToList();
    }

    /// <summary>Opens a new tab in a window.</summary>
    /// <param name="view">The window.</param>
    /// <param name="cwd">WSL directory of the session.</param>
    /// <param name="kind">What runs in the tab.</param>
    public void NewTab(SessionWindowView view, string cwd, TabKind kind = TabKind.Claude)
    {
        view.ShowAddedTab(_service.NewTab(view.Model.Id, cwd, kind));
    }

    /// <summary>Opens a new tab of a kind in a window: in its program's own folder, or else in that of the window's selected tab.</summary>
    /// <param name="view">The window.</param>
    /// <param name="kind">What runs in the tab.</param>
    public void NewTab(SessionWindowView view, TabKind kind)
    {
        SessionTab? selected = view.Model.SelectedTabId is TabId tabId ? view.Model.FindTab(tabId) : null;
        NewTab(view, _settings.FixedCwdFor(kind) ?? selected?.Cwd ?? _service.DefaultCwd, kind);
    }

    /// <summary>Asks for a directory, then opens a new tab there.</summary>
    /// <param name="view">The window.</param>
    /// <param name="initial">Directory shown at first.</param>
    public void NewTabIn(SessionWindowView view, string initial)
    {
        string? cwd = FolderPrompt.Ask(view, SuggestedFolders(), initial);
        if (cwd is not null)
        {
            NewTab(view, cwd);
        }
    }

    /// <summary>Opens a new window with one tab of a kind, in its program's own folder or else in the default directory.</summary>
    /// <param name="kind">What runs in the tab.</param>
    public void NewWindow(TabKind kind = TabKind.Claude)
    {
        Show(_service.NewWindow(_settings.FixedCwdFor(kind) ?? _service.DefaultCwd, WindowBounds.Default, kind));
    }

    /// <summary>Selects a tab.</summary>
    /// <param name="view">The window.</param>
    /// <param name="tabId">The tab.</param>
    public void SelectTab(SessionWindowView view, TabId tabId)
    {
        _service.SelectTab(view.Model.Id, tabId);
        view.Refresh();
    }

    /// <summary>Moves a tab to another place in its window.</summary>
    /// <param name="view">The window.</param>
    /// <param name="tabId">The tab.</param>
    /// <param name="index">Its new place, counted from 0.</param>
    public void MoveTab(SessionWindowView view, TabId tabId, int index)
    {
        if (_service.MoveTab(view.Model.Id, tabId, index))
        {
            view.RefreshDisplay();
        }
    }

    /// <summary>Closes a tab; a window left without tabs closes too.</summary>
    /// <param name="view">The window.</param>
    /// <param name="tabId">The tab.</param>
    public void CloseTab(SessionWindowView view, TabId tabId)
    {
        if (_service.CloseTab(view.Model.Id, tabId))
        {
            AfterTabRemoved(view, tabId);
        }
    }

    /// <summary>Reopens the most recently closed tab in a window.</summary>
    /// <param name="view">The window.</param>
    public void ReopenClosedTab(SessionWindowView view)
    {
        SessionTab? tab = _service.ReopenClosedTab(view.Model.Id);
        if (tab is not null)
        {
            view.ShowAddedTab(tab);
        }
    }

    /// <summary>Reopens a closed window.</summary>
    /// <param name="windowId">The window.</param>
    public void ReopenWindow(WindowId windowId)
    {
        Show(_service.ReopenWindow(windowId));
    }

    /// <summary>Drops a closed window for good.</summary>
    /// <param name="windowId">The window.</param>
    public void ForgetWindow(WindowId windowId)
    {
        _service.ForgetWindow(windowId);
    }

    /// <summary>Starts the session of a failed or sleeping tab again, resumed.</summary>
    /// <param name="tabId">The tab.</param>
    public void Resume(TabId tabId)
    {
        Lifecycle.Resume(tabId);
    }

    /// <summary>
    /// Starts the session of every tab of the open windows that sleeps or was never shown, without selecting
    /// it. They start one after the other, so that they do not all load at once; a second call while they
    /// start does nothing.
    /// </summary>
    public void WakeAll()
    {
        _ = WakeAllAsync();
    }

    private async Task WakeAllAsync()
    {
        if (_waking)
        {
            return;
        }
        _waking = true;
        try
        {
            foreach (SessionWindowView view in _views.Values.ToList())
            {
                foreach (TabId tabId in view.TabsToWake())
                {
                    // The wait leaves time to close the tab or its window, to wake the tab, or to quit.
                    if (_service.IsShuttingDown || _updating || !_views.ContainsValue(view))
                    {
                        break;
                    }
                    if (!view.TabsToWake().Contains(tabId))
                    {
                        continue;
                    }
                    Lifecycle.EnsureRunning(tabId);
                    await Task.Delay(WakeDelay).ConfigureAwait(true);
                }
            }
        }
        finally
        {
            _waking = false;
        }
    }

    /// <summary>Starts the session of one tab asleep or never shown, without selecting it, as WakeAll does.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>Done, also when its session already runs; NoSuchWindow when no open window holds it.</returns>
    public WindowOutcome Wake(TabId tabId)
    {
        SessionWindowView? view = _views.Values.FirstOrDefault(candidate => candidate.Model.FindTab(tabId) is not null);
        if (view is null)
        {
            return WindowOutcome.NoSuchWindow;
        }
        if (!_service.IsShuttingDown && !_updating && view.TabsToWake().Contains(tabId))
        {
            Lifecycle.EnsureRunning(tabId);
        }
        return WindowOutcome.Done;
    }

    /// <summary>Gives a failed tab a new session in the same directory.</summary>
    /// <param name="tabId">The tab.</param>
    public void RenewSession(TabId tabId)
    {
        Lifecycle.Renew(tabId);
    }

    /// <summary>Records the title a session gave its tab.</summary>
    /// <param name="view">The window.</param>
    /// <param name="tabId">The tab.</param>
    /// <param name="title">The title.</param>
    public void UpdateTitle(SessionWindowView view, TabId tabId, string title)
    {
        SessionTitle parsed = SessionTitle.Parse(title);
        if (parsed.Text.Length > 0)
        {
            _service.UpdateTitle(tabId, parsed.Text);
        }
        view.ShowStatus(Lifecycle.OnTitle(tabId, parsed, view.IsWatched(tabId)));
    }

    /// <summary>Records where a window is.</summary>
    /// <param name="view">The window.</param>
    /// <param name="bounds">Its position and size.</param>
    public void UpdateBounds(SessionWindowView view, WindowBounds bounds)
    {
        _service.UpdateBounds(view.Model.Id, bounds);
    }

    /// <summary>Applies the end of the process of a tab.</summary>
    /// <param name="view">The window.</param>
    /// <param name="tabId">The tab.</param>
    /// <param name="exitCode">Exit code of the process.</param>
    public void OnTabExited(SessionWindowView view, TabId tabId, int exitCode)
    {
        if (Lifecycle.OnExited(view.Model.Id, tabId, exitCode) == TabExitOutcome.TabClosed)
        {
            AfterTabRemoved(view, tabId);
        }
    }

    /// <summary>Stops following the tabs of a window that closes; the window already ended their processes.</summary>
    /// <param name="view">The window.</param>
    public void OnWindowClosed(SessionWindowView view)
    {
        foreach (SessionTab tab in view.Model.Tabs)
        {
            Lifecycle.Forget(tab.Id);
            _host.Detach(tab.Id);
        }
    }

    /// <summary>Decides whether a window may close now; the closing goes on asynchronously when it may not.</summary>
    /// <param name="view">The window the user is closing.</param>
    /// <returns>True to cancel this closing.</returns>
    public bool OnWindowClosing(SessionWindowView view)
    {
        if (_service.IsShuttingDown)
        {
            return false;
        }
        _ = CloseWindowAsync(view);
        return true;
    }

    /// <summary>Quits the application: follows the sessions one last time, saves, and closes every window.</summary>
    public void Quit()
    {
        _ = QuitAsync();
    }

    /// <summary>Saves at once when Windows ends the session; the records were followed as they changed.</summary>
    public void OnSessionEnding()
    {
        _service.BeginShutdown();
        _timer.Stop();
        _service.SaveFinal();
    }

    private async Task CloseWindowAsync(SessionWindowView view)
    {
        await _service.SynchronizeAsync(view.RunningTabIds.ToList()).ConfigureAwait(true);
        switch (_service.CloseWindow(view.Model.Id))
        {
            case WindowCloseOutcome.Closed:
                Remove(view);
                break;
            case WindowCloseOutcome.QuitApplication:
                await QuitAsync().ConfigureAwait(true);
                break;
            case WindowCloseOutcome.Ignored:
                break;
        }
    }

    private async Task QuitAsync()
    {
        if (_service.IsShuttingDown)
        {
            return;
        }
        _service.BeginShutdown();
        _timer.Stop();
        await _service.SynchronizeAsync(_views.Values.SelectMany(view => view.RunningTabIds).ToList()).ConfigureAwait(true);
        _service.SaveFinal();
        foreach (SessionWindowView view in _views.Values.ToList())
        {
            view.CloseNow();
        }
        Application.Current.Shutdown();
    }

    private async Task SynchronizeAndSaveAsync()
    {
        if (_synchronizing || _service.IsShuttingDown)
        {
            return;
        }
        _synchronizing = true;
        try
        {
            await _service.SynchronizeAsync(Lifecycle.RunningTabIds).ConfigureAwait(true);
            _service.Save();
            await Lifecycle.SleepPassAsync().ConfigureAwait(true);
        }
        finally
        {
            _synchronizing = false;
        }
    }

    private void AfterTabRemoved(SessionWindowView view, TabId tabId)
    {
        Lifecycle.Forget(tabId);
        _host.Detach(tabId);
        view.DropTab(tabId);
        if (view.Model.Tabs.Count == 0)
        {
            _ = CloseWindowAsync(view);
        }
    }

    private void OnRunChanged(TabId tabId)
    {
        ViewOf(tabId)?.ShowRun(tabId);
    }

    private SessionWindowView? ViewOf(TabId tabId)
    {
        return _views.Values.FirstOrDefault(view => view.Model.FindTab(tabId) is not null);
    }

    private void Show(SessionWindow window)
    {
        SessionWindowView view = new(this, window);
        _views[window.Id] = view;
        view.Show();
    }

    private void Remove(SessionWindowView view)
    {
        _views.Remove(view.Model.Id);
        view.CloseNow();
        PublishTabStates();
    }

    private List<string> SuggestedFolders()
    {
        IEnumerable<string> recent = _service.Workspace.Windows
            .SelectMany(window => window.Tabs)
            .Concat(_service.Workspace.ClosedTabs.Select(closed => closed.Tab))
            .Select(tab => tab.Cwd);
        return recent.Concat(FoldersUnder(_service.DefaultCwd)).Distinct().ToList();
    }

    private List<string> FoldersUnder(string wslFolder)
    {
        try
        {
            return Directory.EnumerateDirectories(_settings.WindowsPathOf(wslFolder))
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => !name.StartsWith('.'))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Take(MaxSuggestedFolders)
                .Select(name => wslFolder.TrimEnd('/') + "/" + name)
                .ToList();
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }
}
