using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ClaudeSessions.Adapters;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The whole of Conversations, on a computer as on a phone: the tabs of the open ClaudeSessions windows, grouped by
/// window, and the selected tab's conversation with a field to write to its session. Side by side when there is room;
/// on a narrow screen, the list, then the conversation with a way back.
/// </summary>
public sealed class MainView : UserControl
{
    private const double NarrowWidth = 720;
    private const double ListWidth = 300;
    private const int FollowRounds = 32;

    private static readonly TimeSpan TabsPeriod = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ConversationPeriod = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FollowDelay = TimeSpan.FromMilliseconds(250);

    private readonly Func<Task<ConversationServices>> _connect;
    private readonly Grid _root = new();
    private readonly Grid _layout = new() { ColumnDefinitions = new ColumnDefinitions($"{ListWidth},*") };
    private readonly DockPanel _listPane = new();
    private readonly DockPanel _conversationPane = new();
    private readonly StackPanel _tabList = new() { Margin = new Thickness(8, 0, 16, 12) };
    private readonly Button _back = new() { Content = "‹", FontSize = 22, Padding = new Thickness(12, 0, 14, 4), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _subtitle = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ScrollViewer _scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel _entries = new() { MaxWidth = EntryView.ColumnWidth, Margin = new Thickness(16, 8, 16, 16) };
    private readonly TextBlock _activity = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false, Margin = new Thickness(2, 0, 0, 6) };
    private readonly TextBox _prompt = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44, MaxHeight = 200, PlaceholderText = "Écrire à la session" };
    private readonly Button _send = new() { Content = "Envoyer", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom, IsEnabled = false };
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 0, 0) };
    private readonly TextBlock _statusLine = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 0), FontFamily = Palette.CodeFont, IsVisible = false };
    private readonly DispatcherTimer _tabsTimer = new() { Interval = TabsPeriod };
    private readonly DispatcherTimer _conversationTimer = new() { Interval = ConversationPeriod };
    private readonly Dictionary<TabId, ConversationTab> _current = [];
    private readonly Dictionary<TabId, string> _drafts = [];
    private readonly Dictionary<TabId, List<Attachment>> _draftImages = [];
    private readonly Button _attach = new() { Content = "📎", FontSize = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false };
    private readonly WrapPanel _thumbnails = new() { Margin = new Thickness(0, 0, 0, 6), IsVisible = false };
    // The dialog of Claude Code the selected tab waits on, answered from here; drawn once per dialog, so that the
    // choices made in it stay.
    private readonly ContentControl _promptCard = new() { IsVisible = false };
    private readonly HashSet<string> _answeredPrompts = [];
    private PermissionPrompt? _cardPrompt;
    private bool _readingPrompt;
    // The images chosen for the message being written, sent with it.
    private List<Attachment> _images = [];
    private readonly Dictionary<TabId, Button> _tabButtons = [];
    // The tab states ClaudeSessions published, which this view paints as ClaudeSessions does.
    private IReadOnlyDictionary<TabId, TabState> _published = new Dictionary<TabId, TabState>();
    // The shown tab's session waits for an answer in the terminal, by its transcript.
    private bool _shownAwaits;
    // The app is in front: the window is active, or the phone shows the app.
    private bool _active = true;
    private readonly List<(string Signature, Control Control)> _drawn = [];
    private ConversationServices? _services;
    private string _shape = "";
    private TabId? _selected;
    private SessionId? _shownSession;
    private int _firstShown;
    private int _shownEntries;
    private IReadOnlyList<ConversationEntry> _shownList = [];
    private readonly TextBlock _stickyText = new() { TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _sticky;
    private UserPrompt? _stickyPrompt;
    private Control? _stickyTarget;
    private Control? _empty;
    private (TabId Tab, string Text, int EntriesAtSend, Control Bubble)? _pending;
    private bool _stickToBottom = true;
    private bool _shownPartial;
    private bool _narrow;
    private bool _readingTabs;
    private bool _readingConversation;
    private bool _readingStates;
    private bool _hooked;
    private bool _sending;

    /// <summary>Creates the view; it connects once shown.</summary>
    /// <param name="connect">Opens the services: on this computer at once, from a device through the bridge.</param>
    public MainView(Func<Task<ConversationServices>> connect)
    {
        _connect = connect;
        _sticky = new Border
        {
            Child = _stickyText.Paint(TextBlock.ForegroundProperty, Palette.Text),
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(16, 8, 16, 8),
            BorderThickness = new Thickness(0, 0, 0, 1),
            IsVisible = false,
            Cursor = new Cursor(StandardCursorType.Hand),
        }.Paint(Border.BackgroundProperty, Palette.Bubble).Paint(Border.BorderBrushProperty, Palette.Stroke);
        this.Paint(BackgroundProperty, Palette.Background);
        // On a phone, the bottom of the view follows the top of the keyboard, so the field stays in sight.
        Content = new InputPaneAwareDecorator { Child = _root, Behavior = InputPaneAwareBehavior.Resize };
        BuildList();
        BuildConversation();
        _layout.Children.Add(_listPane);
        Grid.SetColumn(_conversationPane, 1);
        _layout.Children.Add(_conversationPane);
        _tabsTimer.Tick += async (_, _) => await RefreshTabsAsync().ConfigureAwait(true);
        _conversationTimer.Tick += async (_, _) =>
        {
            await RefreshConversationAsync().ConfigureAwait(true);
            await RefreshTabStatesAsync().ConfigureAwait(true);
            await RefreshPromptCardAsync().ConfigureAwait(true);
        };
        // TEMPORARY measure: the UI thread held longer than 100 ms, logged to logcat under DOTNET.
        System.Diagnostics.Stopwatch beat = System.Diagnostics.Stopwatch.StartNew();
        DispatcherTimer watchdog = new() { Interval = TimeSpan.FromMilliseconds(50) };
        watchdog.Tick += (_, _) =>
        {
            long held = beat.ElapsedMilliseconds - 50;
            beat.Restart();
            if (held > 100)
            {
                Console.WriteLine($"[measure] UI held {held} ms");
            }
        };
        watchdog.Start();
        SizeChanged += (_, e) => ApplyWidth(e.NewSize.Width);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_services is null)
        {
            _ = ConnectAsync();
        }
        if (_hooked)
        {
            return;
        }
        _hooked = true;
        if (TopLevel.GetTopLevel(this) is TopLevel top)
        {
            top.BackRequested += (_, args) =>
            {
                if (_narrow && _conversationPane.IsVisible)
                {
                    ShowList();
                    args.Handled = true;
                }
            };
            if (top is Window window)
            {
                window.Activated += (_, _) => SetActive(true);
                window.Deactivated += (_, _) => SetActive(false);
            }
        }
        if (Application.Current?.TryGetFeature<IActivatableLifetime>() is IActivatableLifetime lifetime)
        {
            lifetime.Activated += (_, args) =>
            {
                SetActive(true);
                if (args.Kind == ActivationKind.Background)
                {
                    ResumePolling();
                }
            };
            lifetime.Deactivated += (_, args) =>
            {
                SetActive(false);
                if (args.Kind == ActivationKind.Background)
                {
                    SuspendPolling();
                }
            };
        }
    }

    // Out of sight on a phone, nothing is read: the reads every second through the bridge kept the mobile radio
    // and the processor busy for an app nobody was looking at. Back in sight, everything is read at once.
    private void SuspendPolling()
    {
        Console.WriteLine("[measure] polling suspended");
        _tabsTimer.Stop();
        _conversationTimer.Stop();
    }

    private void ResumePolling()
    {
        if (_services is null || _tabsTimer.IsEnabled)
        {
            return;
        }
        Console.WriteLine("[measure] polling resumed");
        _tabsTimer.Start();
        _conversationTimer.Start();
        _ = RefreshTabsAsync();
        _ = RefreshConversationAsync();
        _ = RefreshTabStatesAsync();
    }

    private void SetActive(bool active)
    {
        _active = active;
        MarkSeen();
        PaintTabs();
    }

    private async Task ConnectAsync()
    {
        ShowMessage("Connexion…", retry: false);
        try
        {
            _services = await Task.Run(_connect).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or InvalidOperationException)
        {
            ShowMessage("Connexion impossible : " + exception.Message, retry: true);
            return;
        }
        _root.Children.Clear();
        _root.Children.Add(_layout);
        _attach.IsVisible = _services.Images is not null;
        ApplyWidth(Bounds.Width);
        _tabsTimer.Start();
        _conversationTimer.Start();
        await RefreshTabsAsync().ConfigureAwait(true);
    }

    private void ShowMessage(string text, bool retry)
    {
        StackPanel panel = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 480 }.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        if (retry)
        {
            Button again = new() { Content = "Réessayer" };
            again.Click += (_, _) => _ = ConnectAsync();
            panel.Children.Add(again);
        }
        _root.Children.Clear();
        _root.Children.Add(panel);
    }

    private void BuildList()
    {
        Grid header = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(16, 12, 16, 8) };
        header.Children.Add(new TextBlock { Text = "Conversations", FontSize = 20, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        Button menu = MenuButton();
        Grid.SetColumn(menu, 1);
        header.Children.Add(menu);
        DockPanel.SetDock(header, Dock.Top);
        _listPane.Children.Add(header);
        _listPane.Children.Add(new ScrollViewer { Content = _tabList, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        _listPane.Paint(BackgroundProperty, Palette.Card);
    }

    private void BuildConversation()
    {
        _back.Click += (_, _) => ShowList();
        Button terminal = new() { Content = "Terminal", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        terminal.Click += async (_, _) =>
        {
            if (_selected is TabId tabId)
            {
                await RunWindowCommandAsync(services => services.Commands.ShowTabAsync(tabId)).ConfigureAwait(true);
            }
        };
        StackPanel titles = new() { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(_title);
        titles.Children.Add(_subtitle.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        Grid header = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(12, 10, 12, 6) };
        header.Children.Add(_back);
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);
        Grid.SetColumn(terminal, 2);
        header.Children.Add(terminal);
        Button menu = MenuButton();
        menu.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(menu, 3);
        header.Children.Add(menu);
        Border bar = new Border { Child = header, BorderThickness = new Thickness(0, 0, 0, 1) }.Paint(Border.BorderBrushProperty, Palette.Stroke);
        DockPanel.SetDock(bar, Dock.Top);
        _conversationPane.Children.Add(bar);

        _send.Click += async (_, _) => await SendAsync().ConfigureAwait(true);
        _prompt.TextChanged += (_, _) => UpdateSend();
        _prompt.AddHandler(KeyDownEvent, OnPromptKey, RoutingStrategies.Tunnel);
        ToolTip.SetTip(_attach, "Joindre des images");
        _attach.Click += async (_, _) => await PickImagesAsync().ConfigureAwait(true);
        Grid input = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        input.Children.Add(_attach);
        Grid.SetColumn(_prompt, 1);
        input.Children.Add(_prompt);
        Grid.SetColumn(_send, 2);
        input.Children.Add(_send);
        StackPanel bottom = new() { MaxWidth = EntryView.ColumnWidth, Margin = new Thickness(16, 4, 16, 12) };
        bottom.Children.Add(_activity.Paint(TextBlock.ForegroundProperty, Palette.Accent));
        bottom.Children.Add(_promptCard);
        bottom.Children.Add(_thumbnails);
        bottom.Children.Add(input);
        bottom.Children.Add(_status.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        bottom.Children.Add(_statusLine.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        DockPanel.SetDock(bottom, Dock.Bottom);
        _conversationPane.Children.Add(bottom);

        _scroller.Content = _entries;
        _scroller.ScrollChanged += (_, e) =>
        {
            // A smaller viewport, when the keyboard opens, keeps the end in sight instead of losing the bottom.
            if (e.ViewportDelta.Y == 0)
            {
                _stickToBottom = _scroller.Offset.Y >= _scroller.Extent.Height - _scroller.Viewport.Height - 48;
            }
            else if (_stickToBottom)
            {
                Dispatcher.UIThread.Post(() => _scroller.ScrollToEnd(), DispatcherPriority.Background);
            }
            ShowStickyPrompt();
        };
        _sticky.PointerPressed += (_, _) => _stickyTarget?.BringIntoView();
        Panel view = new();
        view.Children.Add(_scroller);
        view.Children.Add(_sticky);
        _conversationPane.Children.Add(view);
        ShowEmpty("Choisis un onglet.");
    }

    // The ☰ menu of Conversations on Windows, grouped the same way; built when opened, so that it reflects the
    // selected tab. What starts a program of this computer shows only on Windows, and Quitter only in a window.
    private Button MenuButton()
    {
        // Filled once at once, since a menu without items does not open, then again at each opening.
        MenuFlyout flyout = new();
        FillMenu(flyout);
        flyout.Opening += (_, _) => FillMenu(flyout);
        Button button = new() { Content = "☰", FontSize = 16, Padding = new Thickness(12, 2, 12, 4), VerticalAlignment = VerticalAlignment.Center, Flyout = flyout };
        ToolTip.SetTip(button, "Menu");
        return button;
    }

    private void FillMenu(MenuFlyout flyout)
    {
        ConversationTab? tab = _selected is TabId selected && _current.TryGetValue(selected, out ConversationTab? found) ? found : null;
        flyout.Items.Clear();
        flyout.Items.Add(MenuEntry("Nouvel onglet", tab is not null, () => _ = RunWindowCommandAsync(services => services.Commands.OpenTabAsync(tab!.WindowId))));
        flyout.Items.Add(MenuEntry("Nouvelle fenêtre", true, () => _ = RunWindowCommandAsync(services => services.Commands.OpenWindowAsync())));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(MenuEntry("Afficher le terminal", tab is not null, () => _ = RunWindowCommandAsync(services => services.Commands.ShowTabAsync(tab!.Id))));
        flyout.Items.Add(MenuEntry("Écrire à la session", tab is not null, () =>
        {
            ShowConversationPane();
            _prompt.Focus();
        }));
        flyout.Items.Add(MenuEntry("Aller à un onglet…", true, ShowTabList));
        flyout.Items.Add(new Separator());
        if (OperatingSystem.IsWindows())
        {
            flyout.Items.Add(MenuEntry("Ouvrir ClaudeSessions", true, () => Launch(AppPaths.ClaudeSessionsExecutable)));
        }
        flyout.Items.Add(MenuEntry("Réveiller les sessions de ClaudeSessions", true, () => _ = RunWindowCommandAsync(services => services.Commands.WakeAllAsync())));
        if (OperatingSystem.IsWindows())
        {
            flyout.Items.Add(MenuEntry("Consignes", true, () => Launch(AppPaths.ConsignesExecutable)));
        }
        flyout.Items.Add(new Separator());
        flyout.Items.Add(MenuEntry("Vérifier les mises à jour", true, () => _ = UpdateAsync()));
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            flyout.Items.Add(MenuEntry("Quitter", true, () => desktop.Shutdown()));
        }
    }

    private static MenuItem MenuEntry(string header, bool enabled, Action action)
    {
        MenuItem item = new() { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    // On a phone, the list replaces the conversation; side by side, the selected tab is brought into view.
    private void ShowTabList()
    {
        if (_narrow)
        {
            ShowList();
        }
        if (_selected is TabId selected && _tabButtons.TryGetValue(selected, out Button? button))
        {
            button.BringIntoView();
            button.Focus();
        }
    }

    // Started in the installation folder, never in Conversations' own: a process standing in it would keep
    // Conversations from being replaced.
    private void Launch(string executable)
    {
        try
        {
            using System.Diagnostics.Process? process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable) { UseShellExecute = true, WorkingDirectory = AppPaths.InstallFolder });
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            _status.Text = $"{Path.GetFileNameWithoutExtension(executable)} n'a pas démarré : {exception.Message}";
        }
    }

    // ClaudeSessions asks its questions in its own window, on the computer: say so, since this may be a phone.
    private async Task UpdateAsync()
    {
        if (_services is not ConversationServices services)
        {
            return;
        }
        WindowOutcome outcome = await services.Commands.UpdateAsync().ConfigureAwait(true);
        _status.Text = outcome == WindowOutcome.Done
            ? "La mise à jour a démarré : ClaudeSessions pose ses questions dans sa fenêtre, sur le PC."
            : outcome == WindowOutcome.NoSuchWindow ? "ClaudeSessions n'a aucune fenêtre ouverte pour poser ses questions." : Wording.Window(outcome);
    }

    // Side by side when there is room; one pane at a time on a narrow screen.
    private void ApplyWidth(double width)
    {
        if (width <= 0)
        {
            return;
        }
        _narrow = width < NarrowWidth;
        if (_narrow)
        {
            _layout.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            _layout.ColumnDefinitions[1].Width = new GridLength(0);
            Grid.SetColumn(_conversationPane, 0);
            bool showConversation = _selected is not null && _conversationPane.IsVisible && !_listPane.IsVisible;
            _listPane.IsVisible = !showConversation;
            _conversationPane.IsVisible = showConversation;
            _back.IsVisible = true;
        }
        else
        {
            _layout.ColumnDefinitions[0].Width = new GridLength(ListWidth);
            _layout.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(_conversationPane, 1);
            _listPane.IsVisible = true;
            _conversationPane.IsVisible = true;
            _back.IsVisible = false;
        }
    }

    private void ShowList()
    {
        if (_narrow)
        {
            _conversationPane.IsVisible = false;
            _listPane.IsVisible = true;
            PaintTabs();
        }
    }

    private void ShowConversationPane()
    {
        if (_narrow)
        {
            _listPane.IsVisible = false;
            _conversationPane.IsVisible = true;
        }
    }

    private async Task RefreshTabsAsync()
    {
        if (_readingTabs || _services is not ConversationServices services)
        {
            return;
        }
        _readingTabs = true;
        try
        {
            IReadOnlyList<ConversationTab>? tabs = await Task.Run(services.Tabs.ReadAsync).ConfigureAwait(true);
            if (tabs is null)
            {
                return;
            }
            _current.Clear();
            foreach (ConversationTab tab in tabs)
            {
                _current[tab.Id] = tab;
            }
            string shape = string.Join("\n", tabs.Select(tab => $"{tab.Id}|{tab.Title}|{tab.Cwd}|{tab.Window}|{tab.WindowName}"));
            // A rebuild would take away the field of a window being renamed: it waits for the rename to end.
            if (shape != _shape && !IsRenaming())
            {
                _shape = shape;
                RebuildList(tabs);
            }
        }
        catch (IOException)
        {
            _status.Text = "Le PC ne répond pas ; nouvel essai dans quelques secondes.";
        }
        finally
        {
            _readingTabs = false;
        }
    }

    // One group per window; the selected tab stays selected.
    private void RebuildList(IReadOnlyList<ConversationTab> tabs)
    {
        _tabList.Children.Clear();
        _tabButtons.Clear();
        if (tabs.Count == 0)
        {
            _tabList.Children.Add(EntryView.Secondary("Aucun onglet ouvert dans ClaudeSessions."));
        }
        foreach (IGrouping<int, ConversationTab> window in tabs.GroupBy(tab => tab.Window))
        {
            WindowId windowId = window.First().WindowId;
            Grid header = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 12, 0, 4) };
            header.Children.Add(new WindowHeader(window.Key, window.First().WindowName, typed => _ = RenameWindowAsync(windowId, typed), () => _ = AfterRenameAsync()));
            Button add = new() { Content = "+", FontSize = 14, Padding = new Thickness(10, 0, 10, 2) };
            ToolTip.SetTip(add, "Nouvel onglet dans cette fenêtre");
            add.Click += async (_, _) => await RunWindowCommandAsync(services => services.Commands.OpenTabAsync(windowId)).ConfigureAwait(true);
            Grid.SetColumn(add, 1);
            header.Children.Add(add);
            _tabList.Children.Add(header);
            foreach (ConversationTab tab in window)
            {
                Button button = TabButton(tab);
                _tabButtons[tab.Id] = button;
                _tabList.Children.Add(button);
            }
        }
        if (_selected is TabId selected && !_current.ContainsKey(selected))
        {
            _selected = null;
            ShowEmpty("Cet onglet n'est plus ouvert.");
        }
        PaintTabs();
    }

    private Button TabButton(ConversationTab tab)
    {
        StackPanel texts = new();
        texts.Children.Add(new TextBlock { Text = tab.Title, TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(new TextBlock { Text = Wording.FolderName(tab.Cwd), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis }.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        TextBlock dot = new TextBlock { Text = "●", FontSize = 10, Margin = new Thickness(0, 4, 8, 0), VerticalAlignment = VerticalAlignment.Top, Tag = "dot" }.Paint(TextBlock.ForegroundProperty, Palette.Accent);
        DockPanel content = new();
        DockPanel.SetDock(dot, Dock.Left);
        content.Children.Add(dot);
        content.Children.Add(texts);
        Button button = new()
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 1, 0, 1),
            Background = Brushes.Transparent,
        };
        button.Click += async (_, _) => await SelectAsync(tab.Id).ConfigureAwait(true);
        return button;
    }

    // ClaudeSessions' colors and working dot, as it publishes them; the selected tab is shaded otherwise.
    private void PaintTabs()
    {
        foreach ((TabId tabId, Button button) in _tabButtons)
        {
            if (ColorOf(tabId) is string color)
            {
                button.Paint(BackgroundProperty, color);
            }
            else if (tabId == _selected)
            {
                button.Paint(BackgroundProperty, Palette.Subtle);
            }
            else
            {
                button.ClearValue(BackgroundProperty);
                button.Background = Brushes.Transparent;
            }
            if (button.Content is DockPanel { Children: [TextBlock mark, ..] })
            {
                PaintMark(mark, _published.TryGetValue(tabId, out TabState? state) ? state.Mark : TabMark.None);
            }
        }
    }

    // ClaudeSessions' mark in front of the title: nothing while the session does not run, the green ✳ while it
    // waits for the user, the blue dot while it works.
    private static void PaintMark(TextBlock block, TabMark mark)
    {
        block.Opacity = mark == TabMark.None ? 0 : 1;
        block.Text = mark == TabMark.Idle ? "✳" : "●";
        block.Paint(TextBlock.ForegroundProperty, mark == TabMark.Idle ? Palette.Success : Palette.Accent);
    }

    // Orange too while the shown tab's transcript shows a question waiting, which the hook may not have signaled;
    // the tab watched here shows no color, its look being on its way to ClaudeSessions.
    private string? ColorOf(TabId tabId)
    {
        if (tabId == _selected && _shownAwaits)
        {
            return Palette.Approval;
        }
        if (IsWatched(tabId))
        {
            return null;
        }
        return AttentionOf(tabId) switch
        {
            TabAttention.Approval => Palette.Approval,
            TabAttention.Finished => Palette.Finished,
            _ => null,
        };
    }

    private TabAttention AttentionOf(TabId tabId)
    {
        return _published.TryGetValue(tabId, out TabState? state) ? state.Attention : TabAttention.None;
    }

    // The tab's conversation is in sight: the app is in front and shows it, not only the list.
    private bool IsWatched(TabId tabId)
    {
        return _active && tabId == _selected && _conversationPane.IsVisible;
    }

    // The tab in sight has been seen: ClaudeSessions clears its color everywhere.
    private void MarkSeen()
    {
        if (_services is ConversationServices services && _selected is TabId tabId && IsWatched(tabId) && AttentionOf(tabId) != TabAttention.None)
        {
            _ = services.Commands.MarkSeenAsync(tabId);
        }
    }

    // The states ClaudeSessions publishes, one small file, instead of every tab's transcript.
    private async Task RefreshTabStatesAsync()
    {
        if (_readingStates || _services is not ConversationServices services)
        {
            return;
        }
        _readingStates = true;
        try
        {
            _published = await services.TabStates.ReadAsync().ConfigureAwait(true);
            MarkSeen();
            PaintTabs();
        }
        catch (IOException)
        {
        }
        finally
        {
            _readingStates = false;
        }
    }

    // Shows the dialog the hook offers for the selected tab: the hook removes it once answered, in the terminal or
    // here, so that one still offered still waits. An answered dialog goes at once, before the hook removes it.
    private async Task RefreshPromptCardAsync()
    {
        if (_readingPrompt || _services is not ConversationServices services || _selected is not TabId tabId)
        {
            return;
        }
        _readingPrompt = true;
        try
        {
            PermissionPrompt? read = await Task.Run(() => services.Prompts.ReadAsync(tabId)).ConfigureAwait(true);
            if (_selected == tabId)
            {
                ShowPromptCard(read is not null && !_answeredPrompts.Contains(read.Id) ? read : null);
            }
        }
        catch (IOException)
        {
        }
        finally
        {
            _readingPrompt = false;
        }
    }

    private void ShowPromptCard(PermissionPrompt? prompt)
    {
        if (prompt?.Id == _cardPrompt?.Id)
        {
            return;
        }
        _cardPrompt = prompt;
        _promptCard.Content = prompt is null ? null : PromptCard.Create(
            prompt,
            answer => _ = AnswerPromptAsync(answer),
            autoMode => _ = ApprovePlanAsync(autoMode),
            complaint => _status.Text = complaint);
        _promptCard.IsVisible = prompt is not null;
    }

    private async Task AnswerPromptAsync(PermissionAnswer answer)
    {
        if (_selected is not TabId tabId || _services is not ConversationServices services)
        {
            return;
        }
        AnswerOutcome outcome = await services.Commands.AnswerAsync(tabId, answer).ConfigureAwait(true);
        SettleCard(answer.PromptId, outcome, answer.Allow ? "Réponse envoyée à Claude." : "Refus envoyé à Claude.");
    }

    private async Task ApprovePlanAsync(bool autoMode)
    {
        if (_selected is not TabId tabId || _cardPrompt is not PermissionPrompt plan || _services is not ConversationServices services)
        {
            return;
        }
        AnswerOutcome outcome = await services.Commands.ApprovePlanAsync(tabId, autoMode).ConfigureAwait(true);
        SettleCard(plan.Id, outcome, autoMode ? "Plan approuvé, en mode auto." : "Plan approuvé : chaque modification te sera demandée.");
    }

    // Once answered, or no longer waiting, a dialog goes; ClaudeSessions unreachable leaves it for another try.
    private void SettleCard(string promptId, AnswerOutcome outcome, string done)
    {
        if (outcome is AnswerOutcome.Done or AnswerOutcome.Expired)
        {
            _answeredPrompts.Add(promptId);
            if (_cardPrompt?.Id == promptId)
            {
                ShowPromptCard(null);
            }
        }
        _status.Text = outcome switch
        {
            AnswerOutcome.Done => done,
            AnswerOutcome.Expired => "Ce dialogue n'attend plus de réponse : il en a déjà reçu une dans le terminal.",
            AnswerOutcome.NoSuchTab => "Aucune fenêtre ouverte de ClaudeSessions n'a cet onglet.",
            _ => "ClaudeSessions ne répond pas : il doit être ouvert et à jour.",
        };
    }

    private async Task SelectAsync(TabId tabId)
    {
        if (_selected is TabId previous)
        {
            _drafts[previous] = _prompt.Text ?? "";
            _draftImages[previous] = _images;
        }
        _selected = tabId;
        // A conversation shown is one about to be written to: its session starts at once if it sleeps.
        if (_services is ConversationServices services)
        {
            _ = services.Commands.WakeAsync(tabId);
        }
        _prompt.Text = _drafts.GetValueOrDefault(tabId, "");
        _images = _draftImages.GetValueOrDefault(tabId) ?? [];
        ShowThumbnails();
        _status.Text = "";
        _shownSession = null;
        _activity.IsVisible = false;
        _shownAwaits = false;
        ShowPromptCard(null);
        _ = RefreshPromptCardAsync();
        ShowConversationPane();
        MarkSeen();
        PaintTabs();
        if (_current.TryGetValue(tabId, out ConversationTab? tab))
        {
            // Never the previous tab's conversation under this one's title: empty, then the end, then the whole.
            ShowEmpty("Chargement…");
            _title.Text = tab.Title;
            _subtitle.Text = Wording.FolderName(tab.Cwd);
            await ShowRecentAsync(tab).ConfigureAwait(true);
        }
        await RefreshConversationAsync().ConfigureAwait(true);
    }

    // The end of the transcript, read in one short request, while the whole of a long one comes.
    private async Task ShowRecentAsync(ConversationTab tab)
    {
        if (_services is not ConversationServices services)
        {
            return;
        }
        try
        {
            Conversation? recent = await Task.Run(() => services.Recent.ReadRecentAsync(tab.Session)).ConfigureAwait(true);
            if (_selected == tab.Id && _shownSession != tab.Session && recent is { Entries.Count: > 0 })
            {
                ShowConversation(tab, recent, partial: true);
                ShowActivity(recent);
            }
        }
        catch (IOException)
        {
        }
    }

    private async Task RefreshConversationAsync()
    {
        if (_readingConversation || _services is not ConversationServices services || _selected is not TabId selected || !_current.TryGetValue(selected, out ConversationTab? tab))
        {
            return;
        }
        _readingConversation = true;
        try
        {
            Conversation? conversation = await Task.Run(() => services.Transcripts.ReadAsync(tab.Session)).ConfigureAwait(true);
            StatusLine? statusLine = await Task.Run(() => services.StatusLines.ReadAsync(tab.Session)).ConfigureAwait(true);
            if (_selected == selected)
            {
                ShowConversation(tab, conversation, partial: false);
                ShowStatusLine(statusLine);
                ShowActivity(conversation);
            }
            else
            {
                // Another tab was chosen during this read: read that one now rather than at the next tick.
                Dispatcher.UIThread.Post(() => _ = RefreshConversationAsync());
            }
        }
        catch (IOException)
        {
            _status.Text = "Le PC ne répond pas ; nouvel essai dans une seconde.";
        }
        finally
        {
            _readingConversation = false;
        }
    }

    private void ShowActivity(Conversation? conversation)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        TurnProgress? progress = TurnActivity.Of(conversation, now);
        _activity.IsVisible = progress is not null;
        if (progress is not null)
        {
            _activity.Text = Wording.Activity(progress, now);
        }
        bool awaits = progress is { AwaitsAnswer: true };
        if (awaits != _shownAwaits)
        {
            _shownAwaits = awaits;
            PaintTabs();
        }
    }

    private void ShowStatusLine(StatusLine? statusLine)
    {
        _statusLine.IsVisible = statusLine is not null;
        if (statusLine is null)
        {
            return;
        }
        InlineCollection inlines = [];
        for (int row = 0; row < statusLine.Rows.Count; row++)
        {
            if (row > 0)
            {
                inlines.Add(new LineBreak());
            }
            IReadOnlyList<StatusSegment> segments = statusLine.Rows[row].Segments;
            for (int segment = 0; segment < segments.Count; segment++)
            {
                if (segment > 0)
                {
                    inlines.Add(new Run(" │ "));
                }
                foreach (StatusPart part in segments[segment].Parts)
                {
                    Run run = new(part switch { StatusText text => text.Text, StatusGauge gauge => gauge.Text, _ => "" });
                    if (part.Color is StatusColor color)
                    {
                        run.Foreground = new SolidColorBrush(Color.FromRgb(color.Red, color.Green, color.Blue));
                    }
                    inlines.Add(run);
                }
            }
        }
        _statusLine.Inlines = inlines;
    }

    // Draws again only the entries that changed, usually the last one and the new ones. A partial conversation,
    // the end of the transcript, is drawn whole again once the whole one comes, its entries being numbered apart.
    private void ShowConversation(ConversationTab tab, Conversation? conversation, bool partial)
    {
        _title.Text = tab.Title;
        int prompts = conversation?.Entries.OfType<UserPrompt>().Count() ?? 0;
        _subtitle.Text = partial ? Wording.FolderName(tab.Cwd) : $"{Wording.FolderName(tab.Cwd)} · {prompts} message{(prompts > 1 ? "s" : "")}";
        IReadOnlyList<ConversationEntry> entries = conversation?.Entries ?? [];
        _shownList = entries;
        bool reset = tab.Session != _shownSession || entries.Count < _firstShown || _shownPartial != partial;
        _shownPartial = partial;
        if (reset)
        {
            Reset(tab.Session, entries.Count);
            _stickToBottom = true;
        }
        bool changed = Update(entries);
        _shownEntries = entries.Count;
        if (!changed && !reset)
        {
            return;
        }
        SettlePending(entries);
        if (_stickToBottom)
        {
            Dispatcher.UIThread.Post(() => _scroller.ScrollToEnd(), DispatcherPriority.Background);
        }
    }

    private void Reset(SessionId session, int count)
    {
        _shownSession = session;
        _entries.Children.Clear();
        _drawn.Clear();
        _sticky.IsVisible = false;
        _stickyPrompt = null;
        _empty = null;
        _pending = null;
        _firstShown = Math.Max(0, count - Wording.MaxEntries);
        if (_firstShown > 0)
        {
            _entries.Children.Add(EntryView.Secondary($"Les {_firstShown} premières entrées ne sont pas affichées ; elles restent dans le terminal."));
        }
    }

    // As Claude Code does: while the reply read is below its question, the question stays pinned at the top of
    // the view; touching it scrolls back to it.
    private void ShowStickyPrompt()
    {
        Point? origin = _entries.TranslatePoint(default, _scroller);
        int top = -1;
        for (int index = 0; origin is Point at && index < _drawn.Count; index++)
        {
            if (at.Y + _drawn[index].Control.Bounds.Bottom > 0)
            {
                top = index;
                break;
            }
        }
        UserPrompt? prompt = null;
        Control? target = null;
        // The question of the entry at the top, unless that entry is the question itself, in sight.
        for (int position = _firstShown + top; top >= 0 && position >= 0 && position < _shownList.Count; position--)
        {
            if (_shownList[position] is UserPrompt found)
            {
                int index = position - _firstShown;
                if (index != top)
                {
                    prompt = found;
                    target = index >= 0 ? _drawn[index].Control : null;
                }
                break;
            }
        }
        _stickyTarget = target;
        _sticky.IsVisible = prompt is not null;
        if (prompt is not null && !ReferenceEquals(prompt, _stickyPrompt))
        {
            _stickyText.Text = prompt.Text.Trim();
        }
        _stickyPrompt = prompt;
    }

    private bool Update(IReadOnlyList<ConversationEntry> entries)
    {
        int first = FirstChange(entries);
        if (first < 0)
        {
            return false;
        }
        for (int index = _drawn.Count - 1; index >= first; index--)
        {
            _entries.Children.Remove(_drawn[index].Control);
            _drawn.RemoveAt(index);
        }
        if (_empty is not null)
        {
            _entries.Children.Remove(_empty);
            _empty = null;
        }
        if (_pending is { Bubble: Control pendingBubble })
        {
            _entries.Children.Remove(pendingBubble);
        }
        for (int index = _firstShown + first; index < entries.Count; index++)
        {
            bool final = Wording.IsFinal(entries, index);
            Control control = EntryView.Of(entries[index], final);
            _entries.Children.Add(control);
            _drawn.Add((Wording.Signature(entries[index], final), control));
        }
        if (_drawn.Count == 0)
        {
            _empty = EntryView.Secondary("Aucune conversation enregistrée pour cet onglet.");
            _entries.Children.Add(_empty);
        }
        return true;
    }

    private int FirstChange(IReadOnlyList<ConversationEntry> entries)
    {
        int shown = Math.Max(0, entries.Count - _firstShown);
        int common = Math.Min(shown, _drawn.Count);
        for (int index = 0; index < common; index++)
        {
            int position = _firstShown + index;
            if (Wording.Signature(entries[position], Wording.IsFinal(entries, position)) != _drawn[index].Signature)
            {
                return index;
            }
        }
        return shown != _drawn.Count || (_drawn.Count == 0 && _empty is null) ? common : -1;
    }

    private void ShowEmpty(string text)
    {
        _title.Text = "";
        _subtitle.Text = "";
        _entries.Children.Clear();
        _drawn.Clear();
        _shownSession = null;
        _sticky.IsVisible = false;
        _stickyPrompt = null;
        _empty = EntryView.Secondary(text);
        _entries.Children.Add(_empty);
    }

    private void OnPromptKey(object? sender, KeyEventArgs e)
    {
        // On a phone, the keyboard's Enter writes a new line; the button sends.
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !OperatingSystem.IsAndroid())
        {
            e.Handled = true;
            _ = SendAsync();
        }
    }

    private async Task SendAsync()
    {
        string text = (_prompt.Text ?? "").Trim();
        if (_sending || (text.Length == 0 && _images.Count == 0) || _selected is not TabId tabId || _services is not ConversationServices services)
        {
            return;
        }
        _sending = true;
        _send.IsEnabled = false;
        _status.Text = _images.Count == 0 ? "Envoi…" : "Envoi des images…";
        try
        {
            // The images first: each saved on the computer, its path added to the text, as Claude Code reads them.
            List<string> paths = [];
            foreach (Attachment image in _images)
            {
                if (services.Images is not IImageDrop drop)
                {
                    _status.Text = "Les images ne peuvent pas être envoyées d'ici.";
                    return;
                }
                paths.Add(await drop.SaveAsync(image.Data, image.Extension).ConfigureAwait(true));
            }
            text = ImagePrompt.Append(text, paths);
            PromptOutcome outcome = await services.Commands.SendPromptAsync(tabId, text).ConfigureAwait(true);
            _status.Text = Wording.Sent(outcome);
            if (outcome is PromptOutcome.Sent or PromptOutcome.SentToMenu)
            {
                _prompt.Text = "";
                _drafts.Remove(tabId);
                _images = [];
                _draftImages.Remove(tabId);
                ShowThumbnails();
                if (outcome == PromptOutcome.Sent && !text.StartsWith('/'))
                {
                    ShowPending(tabId, text);
                }
                await FollowSentAsync(tabId).ConfigureAwait(true);
            }
        }
        catch (IOException exception)
        {
            _status.Text = exception.Message;
        }
        finally
        {
            _sending = false;
            UpdateSend();
        }
    }

    private void UpdateSend()
    {
        _send.IsEnabled = !_sending && ((_prompt.Text ?? "").Trim().Length > 0 || _images.Count > 0);
    }

    // The phone's or the computer's own picker, for images only; each is read, checked and shown as a thumbnail.
    private async Task PickImagesAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage)
        {
            _status.Text = "Aucun sélecteur de fichiers ici.";
            return;
        }
        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Images à joindre",
            AllowMultiple = true,
            FileTypeFilter = [FilePickerFileTypes.ImageAll],
        }).ConfigureAwait(true);
        foreach (IStorageFile file in files)
        {
            try
            {
                using MemoryStream copy = new();
                await using (Stream stream = await file.OpenReadAsync().ConfigureAwait(true))
                {
                    await stream.CopyToAsync(copy).ConfigureAwait(true);
                }
                byte[] data = copy.ToArray();
                string? extension = ImagePrompt.ExtensionOf(data);
                if (extension is null)
                {
                    _status.Text = $"{file.Name} : format non pris en charge (PNG, JPEG, GIF, WebP ou BMP).";
                    continue;
                }
                if (data.Length > Adapters.Bridge.BridgeServer.MaxImageBytes)
                {
                    _status.Text = $"{file.Name} dépasse {Adapters.Bridge.BridgeServer.MaxImageBytes / 1024 / 1024} Mo.";
                    continue;
                }
                using MemoryStream decode = new(data);
                _images = [.. _images, new Attachment(data, extension, Bitmap.DecodeToHeight(decode, 72))];
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                _status.Text = $"{file.Name} n'a pas pu être lu : {exception.Message}";
            }
            finally
            {
                file.Dispose();
            }
        }
        ShowThumbnails();
        UpdateSend();
    }

    private void ShowThumbnails()
    {
        _thumbnails.Children.Clear();
        _thumbnails.IsVisible = _images.Count > 0;
        foreach (Attachment image in _images)
        {
            Button remove = new() { Content = "✕", FontSize = 11, Padding = new Thickness(6, 1, 6, 2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            ToolTip.SetTip(remove, "Retirer l'image");
            remove.Click += (_, _) =>
            {
                _images = [.. _images.Where(other => !ReferenceEquals(other, image))];
                ShowThumbnails();
                UpdateSend();
            };
            Grid cell = new() { Margin = new Thickness(0, 0, 6, 6) };
            cell.Children.Add(new Image { Source = image.Thumbnail, Height = 72 });
            cell.Children.Add(remove);
            _thumbnails.Children.Add(cell);
        }
    }

    // An image chosen for a message: its bytes, its format, and a small copy to show above the field.
    private sealed record Attachment(byte[] Data, string Extension, Bitmap Thumbnail);

    // The message just sent, shown at once in grey until Claude Code writes it to the transcript.
    private void ShowPending(TabId tabId, string text)
    {
        if (_pending is { Bubble: Control old })
        {
            _entries.Children.Remove(old);
        }
        Border bubble = EntryView.Bubble(text, pending: true);
        _pending = (tabId, text, _shownEntries, bubble);
        _entries.Children.Add(bubble);
        _stickToBottom = true;
        Dispatcher.UIThread.Post(() => _scroller.ScrollToEnd(), DispatcherPriority.Background);
    }

    // Keeps the pending message last while new entries are drawn, and drops it once its prompt shows up.
    private void SettlePending(IReadOnlyList<ConversationEntry> entries)
    {
        if (_pending is not { } pending)
        {
            return;
        }
        _entries.Children.Remove(pending.Bubble);
        if (pending.Tab != _selected || entries.Skip(pending.EntriesAtSend).OfType<UserPrompt>().Any(prompt => ImagePrompt.SameMessage(prompt.Text, pending.Text)))
        {
            _pending = null;
            return;
        }
        _entries.Children.Add(pending.Bubble);
    }

    private async Task FollowSentAsync(TabId tabId)
    {
        for (int round = 0; round < FollowRounds && _selected == tabId; round++)
        {
            await RefreshConversationAsync().ConfigureAwait(true);
            if (_pending is null && round > 0)
            {
                return;
            }
            await Task.Delay(FollowDelay).ConfigureAwait(true);
        }
    }

    // Sends the name typed, then shows the list again with it, whatever came of it.
    private async Task RenameWindowAsync(WindowId windowId, string typed)
    {
        if (_services is ConversationServices services)
        {
            _status.Text = Wording.Window(await services.Commands.RenameWindowAsync(windowId, typed).ConfigureAwait(true));
        }
        await AfterRenameAsync().ConfigureAwait(true);
    }

    // The list is rebuilt even when nothing changed, so that the header shows its name again.
    private async Task AfterRenameAsync()
    {
        _shape = "";
        await RefreshTabsAsync().ConfigureAwait(true);
    }

    private bool IsRenaming()
    {
        return _tabList.Children.OfType<Grid>().SelectMany(header => header.Children.OfType<WindowHeader>()).Any(header => header.IsEditing);
    }

    private async Task RunWindowCommandAsync(Func<ConversationServices, Task<WindowOutcome>> command)
    {
        if (_services is not ConversationServices services)
        {
            return;
        }
        _status.Text = Wording.Window(await command(services).ConfigureAwait(true));
        await RefreshTabsAsync().ConfigureAwait(true);
    }
}
