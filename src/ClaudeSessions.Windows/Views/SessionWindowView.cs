using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using ClaudeSessions.Adapters;
using ClaudeSessions.Core.Application;
using ClaudeSessions.Core.Application.Dto;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Windows.Hosting;
using ClaudeSessions.Terminal;

namespace ClaudeSessions.Windows.Views;

/// <summary>
/// A window of the application: a strip of tabs, a banner for a failed session, and one terminal
/// per tab, only the selected one visible. It shows what the lifecycle service reports: a tab shown
/// asks the service to run, and a tab put to sleep shows a placeholder until it is shown or woken.
/// </summary>
internal sealed class SessionWindowView : Window
{
    private const double CaptionBarHeight = 36;

    /// <summary>How long a session must stay idle before the taskbar badge shows: at the end of a turn, its title goes back and forth between the idle mark and the spinner.</summary>
    private static readonly TimeSpan BadgeDelay = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan WakeDelay = TimeSpan.FromMilliseconds(400);
    private static readonly int?[] WheelLineChoices = [1, 3, 5, 10, null];
    private static readonly int?[] SleepHourChoices = [1, 2, 4, 8, 24, null];
    private static readonly Uri IconUri = new("pack://application:,,,/Assets/ClaudeSessions.ico");

    private readonly WindowCoordinator _coordinator;
    private readonly TabLifecycleService _lifecycle;
    private readonly Dictionary<TabId, TabTerminal> _terminals = [];
    private readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal };
    private readonly Grid _terminalHost = new();
    private readonly Border _banner = new() { Background = ChromePalette.Banner, Padding = new Thickness(10, 6, 10, 6), Visibility = Visibility.Collapsed };
    private readonly TextBlock _bannerText = new() { Foreground = ChromePalette.Text, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _root = new();
    private readonly TabDragger _dragger;
    private TabRow? _tabRow;
    private TabId? _revealedTab;
    private readonly WindowChrome _chrome = new()
    {
        CaptionHeight = CaptionBarHeight,
        ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
        GlassFrameThickness = new Thickness(0, 0, 0, 1),
        CornerRadius = new CornerRadius(0),
        UseAeroCaptionButtons = false,
    };
    private bool _closeAllowed;
    private readonly DispatcherTimer _badgeDelay = new() { Interval = BadgeDelay };
    private readonly DispatcherTimer _wakeDelay = new() { Interval = WakeDelay };
    private readonly TaskbarItemInfo _taskbarItem = new();

    /// <summary>Creates the view of a window; its terminals start when their tab is shown.</summary>
    /// <param name="coordinator">Runs the use cases behind the window.</param>
    /// <param name="model">The window it shows.</param>
    public SessionWindowView(WindowCoordinator coordinator, SessionWindow model)
    {
        _coordinator = coordinator;
        _lifecycle = coordinator.Lifecycle;
        Model = model;
        _dragger = new TabDragger(_tabStrip, (tabId, index) => _coordinator.MoveTab(this, tabId, index), tabId => _coordinator.SelectTab(this, tabId));
        Background = ChromePalette.Chrome;
        Icon = BitmapFrame.Create(IconUri);
        WindowChrome.SetWindowChrome(this, _chrome);
        WorkAreaMaximizer.Attach(this);
        _root.Child = BuildLayout();
        Content = _root;
        PlaceAtStart(model.Bounds);
        foreach (SessionTab tab in model.Tabs)
        {
            AttachTerminal(tab);
        }
        TaskbarItemInfo = _taskbarItem;
        _badgeDelay.Tick += (_, _) => ShowBadgeIfStillWaiting();
        _wakeDelay.Tick += (_, _) => WakeSelectedTab();
        Loaded += (_, _) => Refresh();
        LocationChanged += (_, _) => ReportBounds();
        SizeChanged += (_, _) => ReportBounds();
        StateChanged += (_, _) => ReportBounds();
        StateChanged += (_, _) => FitToScreen();
        SizeChanged += (_, _) => FitToScreen();
        DpiChanged += (_, _) => FitToScreen();
    }

    /// <summary>The window it shows.</summary>
    public SessionWindow Model { get; }

    /// <summary>Tabs of the window whose session process runs right now.</summary>
    public IEnumerable<TabId> RunningTabIds => Model.Tabs.Select(tab => tab.Id).Where(IsRunning).ToList();

    /// <summary>Tabs whose session does not run because they sleep or were never shown; a session that failed is left to its banner.</summary>
    /// <returns>The tabs to wake, in their order.</returns>
    public IReadOnlyList<TabId> TabsToWake()
    {
        return Model.Tabs.Select(tab => tab.Id).Where(tabId => _lifecycle.StateOf(tabId) == TabRunState.Dormant).ToList();
    }

    /// <summary>Tells how much of a tab of this window the user sees.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>OnScreen for the selected tab of the active window, Selected when the window is not active, else Hidden.</returns>
    public TabVisibility VisibilityOf(TabId tabId)
    {
        if (Model.SelectedTabId != tabId)
        {
            return TabVisibility.Hidden;
        }
        return IsActive ? TabVisibility.OnScreen : TabVisibility.Selected;
    }

    /// <summary>Titles of the running tabs whose session is working, by the spinner in their last title.</summary>
    public IEnumerable<string> BusyTabTitles => Model.Tabs
        .Where(tab => IsRunning(tab.Id) && _lifecycle.Signals.IsWorking(tab.Id))
        .Select(tab => tab.DisplayTitle);

    /// <summary>The state of each tab as this window paints it, published for Conversations.</summary>
    public IEnumerable<KeyValuePair<TabId, TabState>> TabStates => Model.Tabs.Select(tab =>
    {
        TabMark mark = MarkOf(tab.Id);
        return KeyValuePair.Create(tab.Id, new TabState(mark, _lifecycle.Signals.AttentionOf(tab.Id), _coordinator.ContextPercentOf(tab.SessionId), _coordinator.SuggestionOf(tab.Id, mark)));
    });

    /// <summary>Reads the prompt Claude Code suggests on the screen of each waiting tab.</summary>
    /// <returns>The suggestion of each waiting tab that runs; null when its field shows none.</returns>
    public IEnumerable<KeyValuePair<TabId, string?>> ReadSuggestions()
    {
        return Model.Tabs
            .Where(tab => MarkOf(tab.Id) == TabMark.Idle && _terminals.ContainsKey(tab.Id))
            .Select(tab => KeyValuePair.Create(tab.Id, _terminals[tab.Id].PromptSuggestion()));
    }

    private TabMark MarkOf(TabId tabId)
    {
        return _lifecycle.Signals.StatusOf(tabId) is not SessionTitle status || status.Status is null ? TabMark.None
            : status.IsIdle ? TabMark.Idle
            : TabMark.Working;
    }

    /// <summary>The tabs of the window, as the quick switcher lists them.</summary>
    public IEnumerable<TabSwitchEntry> SwitchEntries => Model.Tabs.Select(tab => new TabSwitchEntry(tab.Id, tab.DisplayTitle, tab.Cwd, _lifecycle.Signals.AttentionOf(tab.Id)));

    /// <summary>Sends typed text to the session of the selected tab.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True when a session received it.</returns>
    public bool TypeText(string text)
    {
        return SelectedTerminal()?.TypeText(text) ?? false;
    }

    /// <summary>Runs a command on this window.</summary>
    /// <param name="command">The command.</param>
    /// <returns>True when the command applied and the key must not reach the terminal.</returns>
    public bool TryExecute(AppCommand command)
    {
        TabId? selected = Model.SelectedTabId;
        switch (command)
        {
            case AppCommand.ResumeFailed:
                if (selected is not TabId failed || _lifecycle.StateOf(failed) != TabRunState.Failed)
                {
                    return false;
                }
                _coordinator.Resume(failed);
                return true;
            case AppCommand.NewTab:
                _coordinator.NewTab(this, SelectedCwd());
                return true;
            case AppCommand.NewTabIn:
                _coordinator.NewTabIn(this, SelectedCwd());
                return true;
            case AppCommand.CloseTab:
                if (selected is TabId closing)
                {
                    _coordinator.CloseTab(this, closing);
                }
                return true;
            case AppCommand.ReopenClosedTab:
                _coordinator.ReopenClosedTab(this);
                return true;
            case AppCommand.NewWindow:
                _coordinator.NewWindow();
                return true;
            case AppCommand.NextTab:
            case AppCommand.PreviousTab:
                Model.SelectNeighbour(command == AppCommand.NextTab ? 1 : -1);
                RefreshDisplay();
                _wakeDelay.Stop();
                _wakeDelay.Start();
                return true;
            case AppCommand.SwitchTab:
                _coordinator.OpenTabSwitcher(this);
                return true;
            case AppCommand.ToggleSleep:
                if (selected is TabId toggled)
                {
                    ToggleSleep(toggled);
                }
                return true;
            case AppCommand.Copy:
                SelectedTerminal()?.CopySelection();
                return true;
            case AppCommand.Paste:
                SelectedTerminal()?.PasteClipboard();
                return true;
            case AppCommand.ZoomIn:
            case AppCommand.ZoomOut:
            case AppCommand.ResetZoom:
                _coordinator.Zoom(command);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Shows a tab added to the model.</summary>
    /// <param name="tab">The tab.</param>
    public void ShowAddedTab(SessionTab tab)
    {
        AttachTerminal(tab);
        Refresh();
    }

    /// <summary>Drops the terminal of a tab removed from the model; the coordinator already stopped following it.</summary>
    /// <param name="tabId">The tab.</param>
    public void DropTab(TabId tabId)
    {
        if (_terminals.Remove(tabId, out TabTerminal? terminal))
        {
            terminal.Kill();
            _terminalHost.Children.Remove(terminal);
        }
        Refresh();
    }

    /// <summary>
    /// Shows a change of the run of a tab: the placeholder of a tab put to sleep, the banner of a failed
    /// one. Starts nothing, so that a tab put to sleep while shown stays asleep until shown again.
    /// </summary>
    /// <param name="tabId">The tab.</param>
    public void ShowRun(TabId tabId)
    {
        DormancyReason reason = _lifecycle.ReasonOf(tabId);
        if (_terminals.TryGetValue(tabId, out TabTerminal? terminal) && _lifecycle.StateOf(tabId) == TabRunState.Dormant && SleepingPanel.Explains(reason))
        {
            terminal.ShowPlaceholder(new SleepingPanel(reason, () => _coordinator.Resume(tabId)));
        }
        RefreshDisplay();
    }

    /// <summary>
    /// Shows the state mark the session of a tab put in its last title. A session that finishes working
    /// while nobody watches it colors its tab, and badges the taskbar button when the window is not active.
    /// </summary>
    /// <param name="finishedUnwatched">True when the session just finished working while nobody watched it.</param>
    public void ShowStatus(bool finishedUnwatched)
    {
        if (finishedUnwatched && !IsActive)
        {
            _badgeDelay.Stop();
            _badgeDelay.Start();
        }
        RefreshChrome();
    }

    /// <summary>
    /// Signals that the session of a tab asks for an approval: its tab turns orange and, when the window
    /// is not active, the taskbar button gets an orange badge at once, since the session is stuck meanwhile.
    /// </summary>
    /// <param name="newlyWaiting">True when the tab now waits for an approval nobody saw being asked.</param>
    public void ShowApprovalRequest(bool newlyWaiting)
    {
        if (newlyWaiting && !IsActive)
        {
            ShowBadgeIfStillWaiting();
        }
        RefreshChrome();
    }

    /// <summary>Tells whether the user sees a tab right now: the selected tab of the active window.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when the tab is on screen.</returns>
    public bool IsWatched(TabId tabId)
    {
        return VisibilityOf(tabId) == TabVisibility.OnScreen;
    }

    /// <summary>
    /// Records that the user looks at a tab in Conversations: its color goes, here and in every Conversations.
    /// </summary>
    /// <param name="tabId">The tab, which this window holds.</param>
    public void MarkSeenElsewhere(TabId tabId)
    {
        if (_lifecycle.Signals.Seen(tabId))
        {
            RefreshChrome();
        }
    }

    /// <summary>Types a message sent from Conversations into a tab's session and submits it.</summary>
    /// <param name="tabId">The tab, which this window holds.</param>
    /// <param name="text">The message.</param>
    /// <returns>What became of it.</returns>
    public Task<PromptOutcome> SubmitPromptAsync(TabId tabId, string text)
    {
        if (!_terminals.TryGetValue(tabId, out TabTerminal? terminal))
        {
            return Task.FromResult(PromptOutcome.NoSuchTab);
        }
        return terminal.SubmitPromptAsync(text, step => SubmitTrace.Write(tabId, step));
    }

    /// <summary>Approves the plan a tab's session shows, asked by Conversations.</summary>
    /// <param name="tabId">The tab, which this window holds.</param>
    /// <param name="autoMode">True for « Yes, and use auto mode », false for « Yes, manually approve edits ».</param>
    /// <returns>Done, Expired or NoSuchTab.</returns>
    public AnswerOutcome ApprovePlan(TabId tabId, bool autoMode)
    {
        return _terminals.TryGetValue(tabId, out TabTerminal? terminal) ? terminal.ApprovePlan(autoMode) : AnswerOutcome.NoSuchTab;
    }

    /// <summary>Presses a key in a tab's terminal, asked by Conversations; it goes through even during an approval, which Escape cancels.</summary>
    /// <param name="tabId">The tab, which this window holds.</param>
    /// <param name="key">The key.</param>
    /// <returns>Sent, NoSuchTab or NotRunning.</returns>
    public PromptOutcome SendKey(TabId tabId, SessionKey key)
    {
        if (!_terminals.TryGetValue(tabId, out TabTerminal? terminal))
        {
            return PromptOutcome.NoSuchTab;
        }
        if (key == SessionKey.ClearField && _lifecycle.Signals.StatusOf(tabId) is SessionTitle title && !title.IsIdle)
        {
            return PromptOutcome.Busy;
        }
        return terminal.SendKey(key) ? PromptOutcome.Sent : PromptOutcome.NotRunning;
    }

    /// <summary>Reads what a tab's terminal shows, asked by Conversations.</summary>
    /// <param name="tabId">The tab, which this window holds.</param>
    /// <returns>The screen, or null when its session does not run.</returns>
    public TerminalView? ReadScreen(TabId tabId)
    {
        return _terminals.TryGetValue(tabId, out TabTerminal? terminal) ? terminal.Screen() : null;
    }

    /// <summary>Types characters in a tab's terminal, without Enter, asked by Conversations.</summary>
    /// <param name="tabId">The tab, which this window holds.</param>
    /// <param name="text">The characters; line breaks and other controls are left out.</param>
    /// <returns>What became of them.</returns>
    public PromptOutcome Type(TabId tabId, string text)
    {
        if (!_terminals.TryGetValue(tabId, out TabTerminal? terminal))
        {
            return PromptOutcome.NoSuchTab;
        }
        string printable = new([.. text.Where(c => !char.IsControl(c))]);
        return printable.Length > 0 && terminal.TypeText(printable) ? PromptOutcome.Sent : PromptOutcome.NotRunning;
    }

    /// <summary>Takes a tab's session back to before one of the user's messages, asked by Conversations.</summary>
    /// <param name="tabId">The tab, which this window holds.</param>
    /// <param name="prompt">The text of the message.</param>
    /// <param name="steps">How far up the menu's list the message sits.</param>
    /// <param name="mode">What to restore.</param>
    /// <returns>What became of the rewind.</returns>
    public Task<RewindOutcome> RewindAsync(TabId tabId, string prompt, int steps, RewindMode mode)
    {
        return _terminals.TryGetValue(tabId, out TabTerminal? terminal) ? terminal.RewindAsync(prompt, steps, mode) : Task.FromResult(RewindOutcome.NoSuchTab);
    }

    /// <summary>Redraws the tab strip and shows the selected terminal, which starts when it is dormant.</summary>
    public void Refresh()
    {
        RefreshDisplay();
        if (Model.SelectedTabId is TabId shown && IsLoaded)
        {
            _lifecycle.EnsureRunning(shown);
        }
    }

    /// <summary>Redraws the tab strip and shows the selected terminal, without starting anything.</summary>
    public void RefreshDisplay()
    {
        RefreshChrome();
        TabId? selected = Model.SelectedTabId;
        foreach ((TabId tabId, TabTerminal terminal) in _terminals)
        {
            // Hidden rather than collapsed: a session woken in the background starts at the size it will show.
            terminal.Visibility = tabId == selected ? Visibility.Visible : Visibility.Hidden;
        }
        UpdateBanner(selected);
        if (selected is TabId shown && IsLoaded && IsActive)
        {
            _lifecycle.MarkSeen(shown);
            _terminals[shown].FocusTerminal();
        }
    }

    /// <summary>Gives every terminal of the window a new font size.</summary>
    /// <param name="fontSize">The size, in points.</param>
    public void SetFontSize(short fontSize)
    {
        foreach (TabTerminal terminal in _terminals.Values)
        {
            terminal.SetFontSize(fontSize);
        }
    }

    /// <summary>Repaints every terminal of the window in the theme of the mode in force.</summary>
    public void RepaintTerminals()
    {
        foreach (TabTerminal terminal in _terminals.Values)
        {
            terminal.Repaint();
        }
    }

    /// <summary>Asks every session of the window to repaint its screen, each when its tab is shown.</summary>
    public void RedrawAll()
    {
        foreach (TabTerminal terminal in _terminals.Values)
        {
            terminal.RequestRedraw();
        }
    }

    /// <summary>Stops every session of the window without raising their exit events.</summary>
    public void KillAll()
    {
        foreach (TabTerminal terminal in _terminals.Values)
        {
            terminal.Kill();
        }
    }

    /// <summary>Closes the window for real, without asking the coordinator again.</summary>
    public void CloseNow()
    {
        _closeAllowed = true;
        Close();
    }

    /// <summary>Removes the badge of the taskbar button, and cancels the one about to show.</summary>
    public void ClearBadge()
    {
        _badgeDelay.Stop();
        _taskbarItem.Overlay = null;
    }

    /// <summary>Brings the window to the front.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
    }

    /// <summary>
    /// Gives the keyboard back to the selected terminal when the window becomes active, stops the
    /// taskbar badge of every window of the app, and ends the wait of the selected tab, which the user now sees.
    /// </summary>
    /// <param name="e">The activation event.</param>
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _coordinator.ClearBadges();
        if (Model.SelectedTabId is not TabId selected)
        {
            return;
        }
        if (_lifecycle.Signals.Seen(selected))
        {
            RebuildTabStrip();
        }
        if (_terminals.TryGetValue(selected, out TabTerminal? terminal))
        {
            terminal.FocusTerminal();
        }
    }

    /// <summary>Hands the closing to the coordinator, which decides whether the window closes now.</summary>
    /// <param name="e">The closing event.</param>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closeAllowed)
        {
            e.Cancel = _coordinator.OnWindowClosing(this);
        }
        if (!e.Cancel)
        {
            _wakeDelay.Stop();
            KillAll();
            _coordinator.OnWindowClosed(this);
        }
        base.OnClosing(e);
    }

    private DockPanel BuildLayout()
    {
        Button add = ChromeButton("+", "Nouvel onglet (Ctrl+Maj+T)");
        add.Click += (_, _) => TryExecute(AppCommand.NewTab);
        Button menu = ChromeButton("☰", "Menu");
        menu.Click += (_, _) => OpenMenu(menu);
        CaptionButtons caption = new(this);
        _tabRow = new TabRow(_tabStrip, ChromeButton("◀", "Onglets précédents"), ChromeButton("▶", "Onglets suivants"), add, menu);
        DockPanel strip = new() { LastChildFill = true, Height = CaptionBarHeight };
        DockPanel.SetDock(caption, Dock.Right);
        strip.Children.Add(caption);
        strip.Children.Add(_tabRow);
        _banner.Child = BuildBannerContent();
        DockPanel layout = new();
        DockPanel.SetDock(strip, Dock.Top);
        DockPanel.SetDock(_banner, Dock.Top);
        layout.Children.Add(strip);
        layout.Children.Add(_banner);
        layout.Children.Add(_terminalHost);
        return layout;
    }

    private DockPanel BuildBannerContent()
    {
        Button resume = BannerButton("Reprendre (Entrée)", _coordinator.Resume);
        Button renew = BannerButton("Nouvelle session ici", _coordinator.RenewSession);
        Button close = BannerButton("Fermer (Ctrl+Maj+W)", tabId => _coordinator.CloseTab(this, tabId));
        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        buttons.Children.Add(resume);
        buttons.Children.Add(renew);
        buttons.Children.Add(close);
        DockPanel content = new();
        DockPanel.SetDock(buttons, Dock.Right);
        content.Children.Add(buttons);
        content.Children.Add(_bannerText);
        return content;
    }

    private Button BannerButton(string text, System.Action<TabId> action)
    {
        Button button = new() { Content = text, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        button.Click += (_, _) =>
        {
            if (Model.SelectedTabId is TabId tabId)
            {
                action(tabId);
            }
        };
        return button;
    }

    private static Button ChromeButton(string text, string tooltip)
    {
        return new Button
        {
            Content = text,
            ToolTip = tooltip,
            Foreground = ChromePalette.Text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 4, 10, 4),
            Focusable = false,
        };
    }

    private void OpenMenu(Button anchor)
    {
        ContextMenu menu = new() { PlacementTarget = anchor };
        AppTheme.Dress(menu);
        menu.Items.Add(MenuItem("Nouvel onglet", "Ctrl+Maj+T", () => TryExecute(AppCommand.NewTab)));
        menu.Items.Add(MenuItem("Nouvel onglet dans…", "Ctrl+Maj+O", () => TryExecute(AppCommand.NewTabIn)));
        menu.Items.Add(MenuItem("Nouvelle fenêtre", "Ctrl+Maj+N", () => TryExecute(AppCommand.NewWindow)));
        if (_coordinator.LocalModelEnabled)
        {
            menu.Items.Add(MenuItem("Nouvel onglet " + TabKindTraits.Ollama.ProgramName, "", () => _coordinator.NewTab(this, TabKind.Ollama)));
            menu.Items.Add(MenuItem("Nouvelle fenêtre " + TabKindTraits.Ollama.ProgramName, "", () => _coordinator.NewWindow(TabKind.Ollama)));
        }
        menu.Items.Add(MenuItem("Aller à un onglet…", "Ctrl+Maj+P", () => TryExecute(AppCommand.SwitchTab)));
        menu.Items.Add(MenuItem("Rouvrir l'onglet fermé", "Ctrl+Maj+R", () => TryExecute(AppCommand.ReopenClosedTab)));
        menu.Items.Add(new Separator());
        menu.Items.Add(ClosedWindowsMenu());
        menu.Items.Add(WheelLinesMenu());
        menu.Items.Add(SleepSelectedMenuItem());
        menu.Items.Add(SleepMenu());
        menu.Items.Add(OutdatedSleepMenuItem());
        menu.Items.Add(MenuItem("Réveiller tous les onglets", "", _coordinator.WakeAll));
        menu.Items.Add(LocalModelMenuItem());
        menu.Items.Add(new Separator());
        menu.Items.Add(ConsignesMenuItem());
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("Vérifier les mises à jour", "", () => _coordinator.Update(this)));
        menu.Items.Add(MenuItem("Quitter", "", () => _coordinator.Quit()));
        menu.IsOpen = true;
    }

    private MenuItem ClosedWindowsMenu()
    {
        MenuItem closedWindows = new() { Header = "Fenêtres fermées" };
        foreach (SessionWindow window in _coordinator.ClosedWindows())
        {
            string label = string.Join(", ", window.Tabs.Select(tab => tab.DisplayTitle));
            MenuItem entry = new() { Header = label.Length == 0 ? "(vide)" : label };
            WindowId windowId = window.Id;
            entry.Items.Add(MenuItem("Rouvrir", "", () => _coordinator.ReopenWindow(windowId)));
            entry.Items.Add(MenuItem("Oublier", "", () => _coordinator.ForgetWindow(windowId)));
            closedWindows.Items.Add(entry);
        }
        closedWindows.IsEnabled = closedWindows.Items.Count > 0;
        return closedWindows;
    }

    private MenuItem ConsignesMenuItem()
    {
        MenuItem item = MenuItem("Consignes", "", () => WindowCoordinator.OpenConsignes(this));
        _ = ShowUnreadConsignesAsync(item);
        return item;
    }

    private async System.Threading.Tasks.Task ShowUnreadConsignesAsync(MenuItem item)
    {
        int unread = await _coordinator.CountUnreadConsignesAsync().ConfigureAwait(true);
        if (unread > 0)
        {
            item.Header = $"Consignes ({unread} non {(unread == 1 ? "lue" : "lues")})";
        }
    }

    private MenuItem WheelLinesMenu()
    {
        return ChoiceMenu(
            "Lignes par cran de molette",
            WheelLineChoices,
            lines => lines is int count ? $"{count} {(count == 1 ? "ligne" : "lignes")}" : $"Réglage Windows ({SystemParameters.WheelScrollLines})",
            _coordinator.WheelLines,
            _coordinator.SetWheelLines);
    }

    private MenuItem SleepSelectedMenuItem()
    {
        if (Model.SelectedTabId is TabId selected && _lifecycle.StateOf(selected) == TabRunState.Dormant)
        {
            return WakeMenuItem("Réveiller l'onglet", "Ctrl+Maj+S", selected);
        }
        return SleepMenuItem("Mettre l'onglet en veille", "Ctrl+Maj+S", Model.SelectedTabId);
    }

    private MenuItem SleepMenuItem(string header, string gesture, TabId? tabId)
    {
        MenuItem item = MenuItem(header, gesture, () =>
        {
            if (tabId is TabId target)
            {
                _lifecycle.Suspend(target, DormancyReason.Manual);
            }
        });
        item.IsEnabled = tabId is TabId shown && _lifecycle.CanSuspend(shown, DormancyReason.Manual);
        return item;
    }

    private MenuItem WakeMenuItem(string header, string gesture, TabId tabId)
    {
        MenuItem item = MenuItem(header, gesture, () => _lifecycle.EnsureRunning(tabId));
        item.IsEnabled = _lifecycle.StateOf(tabId) == TabRunState.Dormant;
        return item;
    }

    private MenuItem OutdatedSleepMenuItem()
    {
        MenuItem item = MenuItem("Veille des onglets d'une ancienne version", "", () => _coordinator.SetOutdatedSleep(!_coordinator.OutdatedSleepEnabled));
        item.IsCheckable = true;
        item.IsChecked = _coordinator.OutdatedSleepEnabled;
        return item;
    }

    // Off on a computer without a local model, such as the owner's work one: its tabs are then not offered.
    private MenuItem LocalModelMenuItem()
    {
        MenuItem item = MenuItem("Modèle local (" + TabKindTraits.Ollama.ProgramName + ")", "", () => _coordinator.SetLocalModel(!_coordinator.LocalModelEnabled));
        item.IsCheckable = true;
        item.IsChecked = _coordinator.LocalModelEnabled;
        return item;
    }

    private void OpenTabMenu(Border header, TabId tabId)
    {
        ContextMenu menu = new() { PlacementTarget = header };
        AppTheme.Dress(menu);
        menu.Items.Add(_lifecycle.StateOf(tabId) == TabRunState.Dormant
            ? WakeMenuItem("Réveiller", "", tabId)
            : SleepMenuItem("Mettre en veille", "", tabId));
        MenuItem others = MenuItem("Mettre en veille les autres onglets", "", () => _lifecycle.SuspendOthers(Model.Tabs.Select(tab => tab.Id), tabId));
        others.IsEnabled = Model.Tabs.Any(tab => tab.Id != tabId && _lifecycle.CanSuspend(tab.Id, DormancyReason.Manual));
        menu.Items.Add(others);
        menu.IsOpen = true;
    }

    private void ToggleSleep(TabId tabId)
    {
        if (_lifecycle.StateOf(tabId) == TabRunState.Dormant)
        {
            _lifecycle.EnsureRunning(tabId);
            return;
        }
        _lifecycle.Suspend(tabId, DormancyReason.Manual);
    }

    private MenuItem SleepMenu()
    {
        return ChoiceMenu(
            "Veille des onglets inactifs",
            SleepHourChoices,
            hours => hours is int count ? $"Après {count} h" : "Jamais",
            _coordinator.HoursBeforeSleep,
            _coordinator.SetHoursBeforeSleep);
    }

    private static MenuItem ChoiceMenu(string header, int?[] choices, Func<int?, string> label, int? current, Action<int?> choose)
    {
        MenuItem parent = new() { Header = header };
        foreach (int? choice in choices)
        {
            MenuItem entry = MenuItem(label(choice), "", () => choose(choice));
            entry.IsChecked = current == choice;
            parent.Items.Add(entry);
        }
        return parent;
    }

    private bool IsRunning(TabId tabId)
    {
        return _lifecycle.StateOf(tabId) == TabRunState.Running;
    }

    private static MenuItem MenuItem(string header, string gesture, System.Action action)
    {
        MenuItem item = new() { Header = header, InputGestureText = gesture };
        item.Click += (_, _) => action();
        return item;
    }

    private void AttachTerminal(SessionTab tab)
    {
        TabId tabId = tab.Id;
        TabTerminal terminal = _coordinator.CreateTerminal(tabId, tab.Kind);
        terminal.TitleChanged += title => _coordinator.UpdateTitle(this, tabId, title);
        terminal.Exited += exitCode => _coordinator.OnTabExited(this, tabId, exitCode);
        terminal.InputWritten += data => _lifecycle.OnInput(tabId, data);
        _terminals[tabId] = terminal;
        _terminalHost.Children.Add(terminal);
    }

    private void RebuildTabStrip()
    {
        _tabStrip.Children.Clear();
        foreach (SessionTab tab in Model.Tabs)
        {
            _tabStrip.Children.Add(TabHeader(tab));
        }
        _tabRow?.LayoutTabs();
        RevealSelectedTab();
        _coordinator.PublishTabStates();
    }

    private void RevealSelectedTab()
    {
        TabId? selected = Model.SelectedTabId;
        if (selected == _revealedTab)
        {
            return;
        }
        _revealedTab = selected;
        FrameworkElement? header = _tabStrip.Children.OfType<FrameworkElement>().FirstOrDefault(child => child.Tag is TabId tabId && tabId == selected);
        if (header is not null)
        {
            _tabRow?.Reveal(header);
        }
    }

    private Border TabHeader(SessionTab tab)
    {
        TabId tabId = tab.Id;
        string prefix = _lifecycle.StateOf(tabId) == TabRunState.Failed ? "⚠ " : "";
        StackPanel label = new() { Orientation = Orientation.Horizontal };
        Brush text = TabText(tabId);
        if (_lifecycle.Signals.StatusOf(tabId) is SessionTitle status && status.Status is string mark)
        {
            label.Children.Add(new TextBlock { Text = mark, Foreground = status.IsIdle ? ChromePalette.IdleMark : text, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        label.Children.Add(new TextBlock { Text = prefix + tab.DisplayTitle, Foreground = text, FontWeight = tabId == Model.SelectedTabId ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center });
        Border header = new()
        {
            Child = label,
            Background = TabBackground(tabId),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 4, 2, 0),
            CornerRadius = new CornerRadius(4, 4, 0, 0),
            ClipToBounds = true,
            ToolTip = tab.DisplayTitle + "\n" + tab.Cwd,
            Tag = tabId,
        };
        header.PreviewMouseLeftButtonDown += (_, e) => _dragger.Press(tabId, e);
        header.MouseLeftButtonUp += (_, _) => _coordinator.SelectTab(this, tabId);
        header.MouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                _coordinator.CloseTab(this, tabId);
            }
        };
        header.MouseRightButtonUp += (_, e) =>
        {
            OpenTabMenu(header, tabId);
            e.Handled = true;
        };
        return header;
    }

    private SolidColorBrush TabText(TabId tabId)
    {
        if (_lifecycle.StateOf(tabId) == TabRunState.Dormant && SleepingPanel.Explains(_lifecycle.ReasonOf(tabId)))
        {
            return ChromePalette.DormantText;
        }
        return tabId == Model.SelectedTabId ? ChromePalette.SelectedTabText : ChromePalette.Text;
    }

    private SolidColorBrush TabBackground(TabId tabId)
    {
        if (tabId == Model.SelectedTabId)
        {
            return ChromePalette.SelectedTab;
        }
        return _lifecycle.Signals.AttentionOf(tabId) switch
        {
            TabAttention.Approval => ChromePalette.ApprovalTab,
            TabAttention.Finished => ChromePalette.WaitingTab,
            _ => ChromePalette.IdleTab,
        };
    }

    /// <summary>
    /// Redraws the tabs, the badge and the window title, without touching the terminals. A session
    /// changes its title at each frame of its spinner; giving the terminal the focus each time would
    /// disturb a mouse selection in progress.
    /// </summary>
    private void RefreshChrome()
    {
        TabId? selected = Model.SelectedTabId;
        if (selected is TabId watched && IsActive)
        {
            _lifecycle.Signals.Seen(watched);
        }
        if (!Model.Tabs.Any(tab => _lifecycle.Signals.IsWaiting(tab.Id)))
        {
            ClearBadge();
        }
        RebuildTabStrip();
        Title = "Claude — " + (selected is TabId id ? Model.FindTab(id)?.DisplayTitle : "");
    }

    private void WakeSelectedTab()
    {
        _wakeDelay.Stop();
        if (Model.SelectedTabId is TabId reached)
        {
            _lifecycle.EnsureRunning(reached);
        }
    }

    private void ShowBadgeIfStillWaiting()
    {
        _badgeDelay.Stop();
        if (IsActive || !Model.Tabs.Any(tab => _lifecycle.Signals.IsWaiting(tab.Id)))
        {
            return;
        }
        _taskbarItem.Overlay = Model.Tabs.Any(tab => _lifecycle.Signals.AttentionOf(tab.Id) == TabAttention.Approval) ? ChromePalette.ApprovalBadge : ChromePalette.WaitingBadge;
    }

    private void UpdateBanner(TabId? selected)
    {
        if (selected is TabId tabId && _lifecycle.StateOf(tabId) == TabRunState.Failed && _lifecycle.ExitCodeOf(tabId) is int exitCode)
        {
            _bannerText.Text = $"Session terminée (code {exitCode}). Si le dossier {Model.FindTab(tabId)?.Cwd} n'existe plus, choisis « Nouvelle session ici » ou ferme l'onglet.";
            _banner.Visibility = Visibility.Visible;
            return;
        }
        _banner.Visibility = Visibility.Collapsed;
    }

    private TabTerminal? SelectedTerminal()
    {
        return Model.SelectedTabId is TabId tabId ? _terminals.GetValueOrDefault(tabId) : null;
    }

    private string SelectedCwd()
    {
        return Model.SelectedTabId is TabId tabId ? Model.FindTab(tabId)?.Cwd ?? _coordinator.DefaultCwd : _coordinator.DefaultCwd;
    }

    private void PlaceAtStart(WindowBounds bounds)
    {
        if (bounds.Unit != BoundsUnit.DevicePixels)
        {
            ApplyBounds(bounds);
            return;
        }
        WindowState = bounds.Maximized ? WindowState.Maximized : WindowState.Normal;
        SourceInitialized += (_, _) =>
        {
            if (!WindowPlacer.TryRestore(this, bounds))
            {
                ApplyBounds(WindowBounds.Default with { Maximized = bounds.Maximized });
            }
        };
    }

    private void ApplyBounds(WindowBounds bounds)
    {
        WindowBounds visible = ScreenBounds.KeepVisible(bounds);
        Left = visible.Left;
        Top = visible.Top;
        Width = visible.Width;
        Height = visible.Height;
        WindowState = visible.Maximized ? WindowState.Maximized : WindowState.Normal;
    }

    private void FitToScreen()
    {
        Thickness overflow = WindowState == WindowState.Maximized ? WorkAreaMaximizer.Overflow(this) : new Thickness(0);
        if (_root.Padding != overflow)
        {
            _root.Padding = overflow;
            _chrome.CaptionHeight = CaptionBarHeight + overflow.Top;
        }
    }

    private void ReportBounds()
    {
        if (IsLoaded && WindowPlacer.Read(this) is WindowBounds bounds)
        {
            _coordinator.UpdateBounds(this, bounds);
        }
    }
}
