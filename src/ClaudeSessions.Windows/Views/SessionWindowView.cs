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
using ClaudeSessions.Core.Application.Dto;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Windows.Hosting;
using ClaudeSessions.Terminal;

namespace ClaudeSessions.Windows.Views;

/// <summary>
/// A window of the application: a strip of tabs, a banner for a failed session, and one terminal
/// per tab, only the selected one visible. A tab starts its session the first time it is shown; a
/// tab put to sleep starts it again when clicked or woken from its placeholder.
/// </summary>
internal sealed class SessionWindowView : Window
{
    private const double CaptionBarHeight = 36;

    /// <summary>How long a session must stay idle before the taskbar badge shows: at the end of a turn, its title goes back and forth between the idle mark and the spinner.</summary>
    private static readonly TimeSpan BadgeDelay = TimeSpan.FromSeconds(1.5);
    private static readonly int?[] WheelLineChoices = [1, 3, 5, 10, null];
    private static readonly int?[] SleepHourChoices = [1, 2, 4, 8, 24, null];
    private static readonly Uri IconUri = new("pack://application:,,,/Assets/ClaudeSessions.ico");

    private readonly WindowCoordinator _coordinator;
    private readonly Dictionary<TabId, TabTerminal> _terminals = [];
    private readonly Dictionary<TabId, int> _failures = [];
    private readonly Dictionary<TabId, SessionTitle> _statuses = [];
    private readonly AttentionTracker _attention = new();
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
    private readonly TaskbarItemInfo _taskbarItem = new();

    /// <summary>Creates the view of a window; its terminals start when their tab is shown.</summary>
    /// <param name="coordinator">Runs the use cases behind the window.</param>
    /// <param name="model">The window it shows.</param>
    public SessionWindowView(WindowCoordinator coordinator, SessionWindow model)
    {
        _coordinator = coordinator;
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

    /// <summary>Tabs whose session process runs right now.</summary>
    public IEnumerable<TabId> RunningTabIds => _terminals.Where(pair => pair.Value.IsRunning).Select(pair => pair.Key);

    /// <summary>Running tabs, as the idle suspension needs to judge them.</summary>
    /// <returns>One candidate per running tab.</returns>
    public IReadOnlyList<IdleCandidate> SleepCandidates()
    {
        return Model.Tabs
            .Where(tab => _terminals.TryGetValue(tab.Id, out TabTerminal? terminal) && terminal.IsRunning)
            .Select(tab => new IdleCandidate(tab.Id, tab.SessionId, WaitsForUser(tab.Id), IsOnScreen(tab.Id), _terminals[tab.Id].LastTouched))
            .ToList();
    }

    /// <summary>Puts a tab to sleep, unless it changed since it was judged idle.</summary>
    /// <param name="candidate">The tab as it was judged.</param>
    public void SleepIfUnchanged(IdleCandidate candidate)
    {
        TabId tabId = candidate.TabId;
        if (!_terminals.TryGetValue(tabId, out TabTerminal? terminal) || !terminal.IsRunning
            || terminal.LastTouched != candidate.LastTouched || IsOnScreen(tabId) || !WaitsForUser(tabId))
        {
            return;
        }
        _statuses.Remove(tabId);
        terminal.Sleep(new SleepingPanel(() => _coordinator.Relaunch(this, tabId)));
        Refresh();
    }

    /// <summary>Tabs whose session does not run because they sleep or were never shown; a session that failed is left to its banner.</summary>
    /// <returns>The tabs to wake, in their order.</returns>
    public IReadOnlyList<TabId> TabsToWake()
    {
        return Model.Tabs
            .Where(tab => _terminals.TryGetValue(tab.Id, out TabTerminal? terminal) && (terminal.IsSleeping || !terminal.WasLaunched))
            .Select(tab => tab.Id)
            .ToList();
    }

    /// <summary>Tells whether a tab is asleep.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when the tab was put to sleep and not launched since.</returns>
    public bool IsSleeping(TabId tabId)
    {
        return _terminals.TryGetValue(tabId, out TabTerminal? terminal) && terminal.IsSleeping;
    }

    /// <summary>Titles of the running tabs whose session is working, by the spinner in their last title.</summary>
    public IEnumerable<string> BusyTabTitles => Model.Tabs
        .Where(tab => _terminals.TryGetValue(tab.Id, out TabTerminal? terminal) && terminal.IsRunning
            && _statuses.TryGetValue(tab.Id, out SessionTitle? status) && status.Status is not null && !status.IsIdle)
        .Select(tab => tab.DisplayTitle);

    /// <summary>The state of each tab as this window paints it, published for Conversations.</summary>
    public IEnumerable<KeyValuePair<TabId, TabState>> TabStates => Model.Tabs.Select(tab => KeyValuePair.Create(tab.Id, new TabState(
        !_statuses.TryGetValue(tab.Id, out SessionTitle? status) || status.Status is null ? TabMark.None
            : status.IsIdle ? TabMark.Idle
            : TabMark.Working,
        _attention.AttentionOf(tab.Id))));

    /// <summary>The tabs of the window, as the quick switcher lists them.</summary>
    public IEnumerable<TabSwitchEntry> SwitchEntries => Model.Tabs.Select(tab => new TabSwitchEntry(tab.Id, tab.DisplayTitle, tab.Cwd, _attention.AttentionOf(tab.Id)));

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
                if (selected is not TabId failed || !_failures.ContainsKey(failed))
                {
                    return false;
                }
                _coordinator.Relaunch(this, failed);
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
                Refresh();
                return true;
            case AppCommand.SwitchTab:
                _coordinator.OpenTabSwitcher(this);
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

    /// <summary>Drops the terminal of a tab removed from the model.</summary>
    /// <param name="tabId">The tab.</param>
    public void DropTab(TabId tabId)
    {
        if (_terminals.Remove(tabId, out TabTerminal? terminal))
        {
            terminal.Kill();
            _terminalHost.Children.Remove(terminal);
        }
        _failures.Remove(tabId);
        _statuses.Remove(tabId);
        _attention.Forget(tabId);
        Refresh();
    }

    /// <summary>Starts, or starts again, the session of a tab.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="commandLine">Command line of its process.</param>
    public void LaunchTab(TabId tabId, string commandLine)
    {
        _failures.Remove(tabId);
        _statuses.Remove(tabId);
        _attention.Forget(tabId);
        _terminals[tabId].Launch(commandLine);
        Refresh();
    }

    /// <summary>Shows the banner of a tab whose session failed.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="exitCode">Exit code of its process.</param>
    public void ShowFailure(TabId tabId, int exitCode)
    {
        _failures[tabId] = exitCode;
        _statuses.Remove(tabId);
        _attention.Forget(tabId);
        Refresh();
    }

    /// <summary>
    /// Shows the state mark the session of a tab put in its last title. A session that finishes working
    /// while nobody watches it colors its tab, and badges the taskbar button when the window is not active.
    /// </summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="title">Its last title.</param>
    public void ShowStatus(TabId tabId, SessionTitle title)
    {
        _statuses[tabId] = title;
        bool watched = tabId == Model.SelectedTabId && IsActive;
        if (_attention.Observe(tabId, title, watched) && !IsActive)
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
    /// <param name="tabId">The tab.</param>
    public void ShowApprovalRequest(TabId tabId)
    {
        bool watched = tabId == Model.SelectedTabId && IsActive;
        if (_attention.RequestApproval(tabId, watched) && !IsActive)
        {
            ShowBadgeIfStillWaiting();
        }
        RefreshChrome();
    }

    /// <summary>
    /// Records that the user looks at a tab in Conversations: its color goes, here and in every Conversations.
    /// </summary>
    /// <param name="tabId">The tab, which this window holds.</param>
    public void MarkSeenElsewhere(TabId tabId)
    {
        if (_attention.Seen(tabId))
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
        if (key == SessionKey.ClearField && _statuses.TryGetValue(tabId, out SessionTitle? title) && !title.IsIdle)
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

    /// <summary>Redraws the tab strip and shows the selected terminal, starting its session if needed.</summary>
    public void Refresh()
    {
        RefreshChrome();
        TabId? selected = Model.SelectedTabId;
        foreach ((TabId tabId, TabTerminal terminal) in _terminals)
        {
            // Hidden rather than collapsed: a session woken in the background starts at the size it will show.
            terminal.Visibility = tabId == selected ? Visibility.Visible : Visibility.Hidden;
        }
        UpdateBanner(selected);
        if (selected is not TabId shown || !IsLoaded)
        {
            return;
        }
        TabTerminal current = _terminals[shown];
        if (!current.WasLaunched && !current.IsSleeping)
        {
            current.Launch(_coordinator.CommandLineFor(shown));
        }
        if (IsActive)
        {
            current.MarkSeen();
            current.FocusTerminal();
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
        if (_attention.Seen(selected))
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
            KillAll();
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
        Button resume = BannerButton("Reprendre (Entrée)", tabId => _coordinator.Relaunch(this, tabId));
        Button renew = BannerButton("Nouvelle session ici", tabId => _coordinator.RenewSession(this, tabId));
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
        menu.Items.Add(MenuItem("Aller à un onglet…", "Ctrl+Maj+P", () => TryExecute(AppCommand.SwitchTab)));
        menu.Items.Add(MenuItem("Rouvrir l'onglet fermé", "Ctrl+Maj+R", () => TryExecute(AppCommand.ReopenClosedTab)));
        menu.Items.Add(new Separator());
        menu.Items.Add(ClosedWindowsMenu());
        menu.Items.Add(WheelLinesMenu());
        menu.Items.Add(SleepMenu());
        menu.Items.Add(MenuItem("Réveiller tous les onglets", "", _coordinator.WakeAll));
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

    private bool WaitsForUser(TabId tabId)
    {
        return _statuses.TryGetValue(tabId, out SessionTitle? status) && status.IsIdle;
    }

    private bool IsOnScreen(TabId tabId)
    {
        return IsActive && Model.SelectedTabId == tabId;
    }

    private static MenuItem MenuItem(string header, string gesture, System.Action action)
    {
        MenuItem item = new() { Header = header, InputGestureText = gesture };
        item.Click += (_, _) => action();
        return item;
    }

    private void AttachTerminal(SessionTab tab)
    {
        TabTerminal terminal = _coordinator.CreateTerminal();
        TabId tabId = tab.Id;
        terminal.TitleChanged += title => _coordinator.UpdateTitle(this, tabId, title);
        terminal.Exited += exitCode => _coordinator.OnTabExited(this, tabId, exitCode);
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
        string prefix = _failures.ContainsKey(tabId) ? "⚠ " : "";
        StackPanel label = new() { Orientation = Orientation.Horizontal };
        Brush text = tabId == Model.SelectedTabId ? ChromePalette.SelectedTabText : ChromePalette.Text;
        if (_statuses.TryGetValue(tabId, out SessionTitle? status) && status.Status is string mark)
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
        return header;
    }

    private SolidColorBrush TabBackground(TabId tabId)
    {
        if (tabId == Model.SelectedTabId)
        {
            return ChromePalette.SelectedTab;
        }
        return _attention.AttentionOf(tabId) switch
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
            _attention.Seen(watched);
        }
        if (!Model.Tabs.Any(tab => _attention.IsWaiting(tab.Id)))
        {
            ClearBadge();
        }
        RebuildTabStrip();
        Title = "Claude — " + (selected is TabId id ? Model.FindTab(id)?.DisplayTitle : "");
    }

    private void ShowBadgeIfStillWaiting()
    {
        _badgeDelay.Stop();
        if (IsActive || !Model.Tabs.Any(tab => _attention.IsWaiting(tab.Id)))
        {
            return;
        }
        _taskbarItem.Overlay = Model.Tabs.Any(tab => _attention.AttentionOf(tab.Id) == TabAttention.Approval) ? ChromePalette.ApprovalBadge : ChromePalette.WaitingBadge;
    }

    private void UpdateBanner(TabId? selected)
    {
        if (selected is TabId tabId && _failures.TryGetValue(tabId, out int exitCode))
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
