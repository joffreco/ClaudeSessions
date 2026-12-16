using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Consignes;
using ClaudeSessions.Adapters.Files;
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
    private const int FollowRounds = 32;

    private static readonly TimeSpan TabsPeriod = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ConversationPeriod = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FollowDelay = TimeSpan.FromMilliseconds(250);
    // How long a message sent may stay missing from the transcript while Claude is idle.
    private static readonly TimeSpan PendingPatience = TimeSpan.FromSeconds(45);
    // The entries drawn first when a conversation opens, before older ones fill the view; then how long a batch of
    // older entries may take to build, the layout coming on top.
    private const int FirstBatch = 6;
    private static readonly TimeSpan BatchBudget = TimeSpan.FromMilliseconds(50);
    // The image files a paste joins to the message; their content is checked again when read.
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp" };

    private readonly Func<Task<ConversationServices>> _connect;
    private readonly Grid _root = new();
    // The list, the splitter that resizes it on a computer, the conversation.
    private readonly Grid _layout = new() { ColumnDefinitions = new ColumnDefinitions("320,0,*") };
    private readonly GridSplitter _splitter = new() { Width = 5, Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns, IsVisible = false };
    // On a computer, the whole view scaled by the zoom, as the WPF app zoomed its window.
    private readonly LayoutTransformControl _zoomHost = new();
    private double _zoom = ConversationLayout.Default.Zoom;
    private double? _pinchStart;
    private double _listWidth = ConversationLayout.Default.ListWidth;
    // Whether the menu offers the local model's tabs: off on a computer that has none, such as the owner's work one.
    private bool _localModel = ConversationLayout.Default.LocalModel;
    // The windows whose tabs the list hides, and each window's header, painted with its hidden tabs' colors.
    private readonly HashSet<WindowId> _foldedWindows = [];
    private readonly List<WindowMarks> _windowMarks = [];
    private readonly Dictionary<TabId, Spinner> _tabSpinners = [];
    private readonly Dictionary<TabId, Border> _tabBars = [];
    private readonly Dictionary<TabId, IdleMark> _tabIdleMarks = [];
    private readonly Dictionary<TabId, Avalonia.Controls.Shapes.Ellipse> _tabContextDots = [];
    private static readonly IBrush ContextDotBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0x8A, 0x1F));
    private readonly Spinner _activitySpinner = new(12) { Margin = new Thickness(0, 0, 8, 0) };
    private readonly StackPanel _activityRow = new() { Orientation = Orientation.Horizontal, IsVisible = false };

    // The subagents of the shown session, under the activity line, and what was read of them; the one shown over the view.
    private readonly AgentsPanel _agents = new();
    private readonly AgentTracker _agentTracker = new();
    private AgentPanelHandle? _agentPanel;
    // The Space that turned voice typing on or off, kept from the field.
    private bool _swallowSpace;
    // « Ouvrir le dossier », on a computer only.
    private Button? _folderButton;
    private readonly DockPanel _listPane = new();
    private readonly DockPanel _conversationPane = new();
    private readonly StackPanel _tabList = new() { Margin = new Thickness(8, 0, 16, 12) };
    private readonly Button _back = Icons.Button(Icons.Back, "Retour aux onglets");
    private readonly TextBlock _title = new() { FontSize = Look.TitleSize, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _subtitle = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ScrollViewer _scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel _entries = new() { MaxWidth = EntryView.ColumnWidth, Margin = new Thickness(16, 8, 16, 16) };
    private readonly TextBlock _activity = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false, Margin = new Thickness(2, 0, 0, 6) };
    private readonly TextBox _prompt = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44, MaxHeight = 200, PlaceholderText = Wording.WriteToSession, VerticalContentAlignment = VerticalAlignment.Center, FontSize = Look.BodySize };
    // Puts in the field the prompt Claude Code suggests, as Tab does in the terminal; shown while it suggests one.
    private readonly Button _takeSuggestion = new() { Content = Wording.TakeSuggestion, FontSize = Look.CaptionSize, Margin = new Thickness(0, 4, 0, 0), IsVisible = false };
    private readonly Button _send = Icons.Button(Icons.Send, "Envoyer");
    // Shown when a message could not go because the terminal's field held text: empties that field.
    private readonly Button _clearField = new() { Content = "Vider le champ du terminal", FontSize = Look.CaptionSize, Margin = new Thickness(0, 4, 0, 0), IsVisible = false };
    // Shown while Claude works: sends Escape to the session, which interrupts it, as in the terminal.
    private readonly Button _stop = Icons.Button(Icons.Stop, "Stop : interrompt Claude, comme Échap dans le terminal");
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 0, 0) };
    private readonly TextBlock _statusLine = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 0), FontFamily = Palette.CodeFont, IsVisible = false };
    private readonly DispatcherTimer _tabsTimer = new() { Interval = TabsPeriod };
    private readonly DispatcherTimer _conversationTimer = new() { Interval = ConversationPeriod };
    // Through the bridge, each read costs the phone's processor and network: the files are read again only once the
    // bridge says one changed (Changes.WaitAsync), and at the end of each quiet wait. A bridge that cannot watch
    // gets them read every second while they change, and every few seconds once they have been still a while.
    private static readonly TimeSpan WatchWait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan UnsupportedRetry = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StillAfter = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StillConversationPeriod = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan StillTabsPeriod = TimeSpan.FromSeconds(9);
    // A timer tick comes a little early or late: a read is due a little before its period has quite passed.
    private static readonly TimeSpan TickSlack = TimeSpan.FromMilliseconds(200);
    private Action? _stopWatching;
    private bool _watched;
    private bool _conversationDue = true;
    private bool _tabsDue = true;
    private DateTimeOffset _conversationReadAt;
    private DateTimeOffset _tabsReadAt;
    private TaskCompletionSource? _conversationRead;
    // The consignes of the selected tab's window, read every few seconds for the count on their button, and shown
    // above the messages, in a row the splitter resizes, once opened.
    private readonly DispatcherTimer _consignesTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Grid _chatArea = new() { RowDefinitions = new RowDefinitions("0,0,*") };
    private readonly GridSplitter _consignesSplitter = new() { Height = 5, ResizeDirection = GridResizeDirection.Rows, IsVisible = false };
    private readonly Button _consignesButton = new() { Content = "Consignes", IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _threadButton = new() { Content = "Fil", IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0) };
    private ConsignesPanel? _consignesPanel;
    private readonly Dictionary<TabId, TabConsignes> _openConsignes = [];
    private IReadOnlyList<Core.Consignes.Domain.Consigne> _consignes = [];
    private bool _readingConsignes;
    private readonly Dictionary<TabId, ConversationTab> _current = [];
    private readonly Dictionary<TabId, string> _drafts = [];
    private readonly Dictionary<TabId, ScrollMark> _scrollMarks = [];
    private readonly Dictionary<TabId, List<Attachment>> _draftImages = [];
    private readonly Button _star = Icons.Button(Icons.Sparkle, "Mes fonctions : continuer, regard neuf, compacter, modèle, revenir en arrière, joindre des images");

    // The model the shown Claude Code session runs, from its status line, to tick it in the ✦ menu.
    private string? _shownModelId;
    private readonly WrapPanel _thumbnails = new() { Margin = new Thickness(0, 0, 0, 6), IsVisible = false };
    // The dialog of Claude Code the selected tab waits on, answered from here; drawn once per dialog, so that the
    // choices made in it stay.
    private readonly ContentControl _promptCard = new() { IsVisible = false };
    private readonly HashSet<string> _answeredPrompts = [];
    // The compaction the hook tells of in the selected tab, read with its conversation.
    private CompactionSignal? _compaction;
    private bool _shownCompacting;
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
    // The first entry the backfill draws: the oldest ones of a long transcript stay in the terminal.
    private int _floor;
    private bool _backfillPosted;
    private Control? _hiddenNotice;
    private int _shownEntries;
    private IReadOnlyList<ConversationEntry> _shownList = [];
    // The entries read from the shown tab's whole transcript, more than those shown after a rewind.
    private IReadOnlyList<ConversationEntry> _readEntries = [];
    // Where each tab's session went back to, until its transcript moves on: the transcript keeps the old branch.
    private readonly RewindCuts _rewinds = new();
    private readonly TextBlock _stickyText = new() { TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _sticky;
    // The messages, with what is drawn over them.
    private readonly Panel _messagesView = new();
    private readonly SpanSelection _selection;
    private readonly CopyNotice _copyNotice = new();
    private UserPrompt? _stickyPrompt;
    private Control? _stickyTarget;
    private Control? _empty;
    // The messages sent but not yet in the transcript, the first one first: Claude Code records a message sent while
    // it works only when its turn ends.
    private readonly List<PendingMessage> _pending = [];

    // The messages waiting in Claude Code's queue, as last drawn, and their bubbles, kept after every other entry.
    private IReadOnlyList<string> _shownQueued = [];
    private readonly List<Control> _queuedBubbles = [];
    private bool _stickToBottom = true;
    private bool _shownPartial;
    private bool _narrow;
    private bool _readingTabs;
    private bool _readingConversation;
    private bool _readingStates;
    private bool _hooked;
    private bool _sending;
    private bool _terminalOpen;
    private bool _benchOpen;
    private bool _updating;

    /// <summary>Creates the view; it connects once shown.</summary>
    /// <param name="connect">Opens the services: on this computer at once, from a device through the bridge.</param>
    public MainView(Func<Task<ConversationServices>> connect)
    {
        _connect = connect;
        _back.IsVisible = false;
        _star.Paint(ForegroundProperty, Palette.Secondary);
        _star.Click += (_, _) => ShowStarCommands();
        _send.IsEnabled = false;
        _send.Classes.AddRange([Look.SendButton, "accent"]);
        ((PathIcon)_send.Content!).Width = ((PathIcon)_send.Content!).Height = 18;
        _stop.IsVisible = false;
        _stop.Classes.Add(Look.SendButton);
        _stop.Paint(BackgroundProperty, Palette.Stroke);
        ((PathIcon)_stop.Content!).Width = ((PathIcon)_stop.Content!).Height = 14;
        _prompt.Classes.Add(Look.BareField);
        _clearField.Classes.Add(Look.TextButton);
        _takeSuggestion.Classes.Add(Look.TextButton);
        _takeSuggestion.Paint(ForegroundProperty, Palette.Accent);
        _clearField.Paint(ForegroundProperty, Palette.Accent);
        _sticky = new Border
        {
            Child = _stickyText.Paint(TextBlock.ForegroundProperty, Palette.Text),
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(16, 8, 16, 8),
            BorderThickness = new Thickness(0, 0, 0, 1),
            IsVisible = false,
            Cursor = new Cursor(StandardCursorType.Hand),
        }.Paint(Border.BackgroundProperty, Palette.Bubble).Paint(Border.BorderBrushProperty, Palette.Stroke);
        if (Look.IsDesktop)
        {
            // The WPF app's pinned message: a floating card in the conversation's column, not a strip.
            _sticky.CornerRadius = new CornerRadius(16);
            _sticky.Padding = new Thickness(16, 10, 16, 10);
            _sticky.BorderThickness = new Thickness(1);
            _sticky.Margin = new Thickness(16, 6, 16, 0);
            _sticky.MaxWidth = EntryView.ColumnWidth;
            _sticky.BoxShadow = BoxShadows.Parse("0 2 12 0 #40000000");
        }
        this.Paint(BackgroundProperty, Palette.Background);
        AddHandler(AgentLink.OpenEvent, (_, args) => OpenAgent(args.AgentId));
        // On a phone, the bottom of the view follows the top of the keyboard, so the field stays in sight.
        if (Look.IsDesktop)
        {
            _zoomHost.Child = _root;
            Content = _zoomHost;
            AddHandler(KeyDownEvent, OnViewKey, RoutingStrategies.Tunnel);
            AddHandler(PointerWheelChangedEvent, OnViewWheel, RoutingStrategies.Tunnel);
        }
        else
        {
            // Two fingers that spread or pinch zoom the whole view, as Ctrl and the wheel do on a computer.
            _zoomHost.Child = _root;
            Content = new InputPaneAwareDecorator { Child = _zoomHost, Behavior = InputPaneAwareBehavior.Resize };
            GestureRecognizers.Add(new PinchGestureRecognizer());
            AddHandler(PinchEvent, OnPinch);
            AddHandler(PinchEndedEvent, OnPinchEnded);
        }
        _selection = SpanSelection.Attach(_scroller, _entries, _messagesView);
        BuildList();
        BuildConversation();
        _layout.Children.Add(_listPane);
        Grid.SetColumn(_splitter, 1);
        _layout.Children.Add(_splitter);
        _splitter.DragCompleted += (_, _) =>
        {
            _listWidth = _layout.ColumnDefinitions[0].ActualWidth;
            SavePreferences();
        };
        Grid.SetColumn(_conversationPane, 2);
        _layout.Children.Add(_conversationPane);
        _tabsTimer.Tick += async (_, _) =>
        {
            if (!IsDue(ref _tabsDue, ref _tabsReadAt, TabsPeriod, StillTabsPeriod))
            {
                return;
            }
            await RefreshTabsAsync().ConfigureAwait(true);
        };
        _conversationTimer.Tick += async (_, _) =>
        {
            if (!IsDue(ref _conversationDue, ref _conversationReadAt, ConversationPeriod, StillConversationPeriod))
            {
                return;
            }
            await RefreshConversationAsync().ConfigureAwait(true);
            await RefreshTabStatesAsync().ConfigureAwait(true);
            await RefreshPromptCardAsync().ConfigureAwait(true);
            _conversationRead?.TrySetResult();
        };
        _consignesTimer.Tick += async (_, _) => await RefreshConsignesAsync().ConfigureAwait(true);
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
            // On the window: once a message drawn again took the focus with it, no control of this view gets the keys.
            top.AddHandler(KeyDownEvent, OnCopyKey, RoutingStrategies.Tunnel);
            top.AddHandler(GotFocusEvent, (_, args) => _selection.ForgetIfOutside(args.Source), RoutingStrategies.Bubble, handledEventsToo: true);
            top.BackRequested += (_, args) =>
            {
                if (_agentPanel is AgentPanelHandle open)
                {
                    open.Close();
                    args.Handled = true;
                }
                else if (_narrow && _conversationPane.IsVisible)
                {
                    ShowList();
                    args.Handled = true;
                }
            };
            if (top is Window window)
            {
                // Windows' voice typing would go on listening after the window it wrote to is gone.
                window.Closing += (_, _) =>
                {
                    if (_services?.VoiceTyping is { IsOn: true } voice)
                    {
                        voice.Toggle();
                    }
                };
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

    // Whether a timer's reads are due: always on this computer's own files; once the bridge said a file changed, or
    // its wait ended, while it watches; else every period while the files change, and every still period once they
    // have stayed the same a while.
    private bool IsDue(ref bool signalled, ref DateTimeOffset readAt, TimeSpan period, TimeSpan stillPeriod)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        bool due = _services?.Changes is not IFileChanges changes ? true
            : _watched ? signalled
            : now - readAt >= (now - changes.LastChange < StillAfter ? period : stillPeriod) - TickSlack;
        if (due)
        {
            signalled = false;
            readAt = now;
        }
        return due;
    }

    private void StartWatching()
    {
        if (_services?.Changes is not IFileChanges changes || _stopWatching is not null)
        {
            return;
        }
        CancellationTokenSource stop = new();
        _stopWatching = () =>
        {
            stop.Cancel();
            stop.Dispose();
        };
        _ = WatchAsync(changes, stop.Token);
    }

    private void StopWatching()
    {
        _stopWatching?.Invoke();
        _stopWatching = null;
        _watched = false;
    }

    // Marks the reads due each time the bridge says a file changed, or its wait passed quietly, then waits for the
    // conversation to be read again before the next watch, which would else answer at once from what was read before.
    private async Task WatchAsync(IFileChanges changes, CancellationToken stop)
    {
        _watched = true;
        try
        {
            while (true)
            {
                FileChange change;
                try
                {
                    change = await changes.WaitAsync(WatchWait, stop).ConfigureAwait(true);
                }
                catch (IOException)
                {
                    // Unreachable: the timers read at their own pace, and show it, until the bridge answers again.
                    _watched = false;
                    await Task.Delay(TabsPeriod, stop).ConfigureAwait(true);
                    _watched = true;
                    continue;
                }
                if (change == FileChange.Unsupported)
                {
                    // An older ClaudeSessions: the timers read at their own pace; it may be updated meanwhile.
                    _watched = false;
                    await Task.Delay(UnsupportedRetry, stop).ConfigureAwait(true);
                    _watched = true;
                    continue;
                }
                TaskCompletionSource read = new();
                _conversationRead = read;
                _conversationDue = true;
                _tabsDue = true;
                await read.Task.WaitAsync(stop).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // Out of sight on a phone, nothing is read nor turns: the reads every second through the bridge kept the mobile
    // radio and the processor busy for an app nobody was looking at, and the spinners kept the window redrawn. Back
    // in sight, everything is read at once.
    private void SuspendPolling()
    {
        Spinner.Paused = true;
        _tabsTimer.Stop();
        _conversationTimer.Stop();
        _consignesTimer.Stop();
        StopWatching();
    }

    private void ResumePolling()
    {
        Spinner.Paused = false;
        if (_services is null || _tabsTimer.IsEnabled)
        {
            return;
        }
        _tabsTimer.Start();
        _conversationTimer.Start();
        StartWatching();
        _ = RefreshTabsAsync();
        _ = RefreshConversationAsync();
        _ = RefreshTabStatesAsync();
        StartConsignes();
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
        if (_folderButton is not null)
        {
            _folderButton.IsVisible = _services.WindowsPathOf is not null;
        }
        if (_services.Layout is IConversationLayoutStore preferences)
        {
            ConversationLayout kept = preferences.Load();
            _listWidth = kept.ListWidth;
            _localModel = kept.LocalModel;
            ApplyZoom(kept.Zoom);
        }
        ApplyWidth(Bounds.Width);
        _tabsTimer.Start();
        _conversationTimer.Start();
        StartWatching();
        await RefreshTabsAsync().ConfigureAwait(true);
        StartConsignes();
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
        if (Look.IsDesktop)
        {
            BuildDesktopList();
            return;
        }
        Grid header = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(Look.Space4, Look.Space2, Look.Space1, Look.Space2) };
        header.Children.Add(new TextBlock { Text = "Conversations", FontSize = 20, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        Button menu = MenuButton();
        Grid.SetColumn(menu, 1);
        header.Children.Add(menu);
        DockPanel.SetDock(header, Dock.Top);
        _listPane.Children.Add(header);
        _listPane.Children.Add(new ScrollViewer { Content = _tabList, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        _listPane.Paint(BackgroundProperty, Palette.Card);
    }

    // On a computer, the WPF app's list: a toolbar with the menu and « Nouvelle fenêtre », and the tree of windows on
    // the window's own background.
    private void BuildDesktopList()
    {
        Button menu = MenuButton();
        menu.Classes.Remove(Look.IconButton);
        menu.Content = "☰";
        menu.Padding = new Thickness(10, 4, 10, 4);
        menu.Width = double.NaN;
        menu.Height = double.NaN;
        Button newWindow = new() { Content = "Nouvelle fenêtre", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6, 0, 0, 0) };
        newWindow.Click += async (_, _) => await RunWindowCommandAsync(services => services.Commands.OpenWindowAsync()).ConfigureAwait(true);
        StackPanel toolbar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, Look.Space2) };
        toolbar.Children.Add(menu);
        toolbar.Children.Add(newWindow);
        DockPanel.SetDock(toolbar, Dock.Top);
        _listPane.Children.Add(toolbar);
        _tabList.Margin = new Thickness(0, 0, 6, 8);
        _listPane.Children.Add(new ScrollViewer { Content = _tabList, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        _listPane.Margin = new Thickness(8, 8, 0, 8);
    }

    private void BuildConversation()
    {
        _back.Click += (_, _) => ShowList();
        Button terminal = Icons.Button(Icons.Terminal, "Terminal : l'écran du terminal de l'onglet, pour ses menus");
        terminal.Click += async (_, _) => await OpenTerminalAsync().ConfigureAwait(true);
        StackPanel titles = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Look.Space1, 0, Look.Space2, 0) };
        titles.Children.Add(_title);
        titles.Children.Add(_subtitle.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        Grid header = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto,Auto"), Margin = new Thickness(Look.Space1, Look.Space1, Look.Space1, Look.Space1) };
        header.Children.Add(_back);
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);
        ToolTip.SetTip(_consignesButton, "Les consignes de cet onglet, au-dessus des messages");
        _consignesButton.Padding = new Thickness(12, 6, 12, 6);
        _consignesButton.Margin = new Thickness(0, 0, 6, 0);
        _consignesButton.Click += (_, _) => ToggleConsignes();
        Grid.SetColumn(_consignesButton, 2);
        header.Children.Add(_consignesButton);
        ToolTip.SetTip(_threadButton, "Fil : ce que le modèle a fait en arrière-plan (réflexion, outils, requêtes exactes)");
        _threadButton.Click += (_, _) => ToggleThread();
        Grid.SetColumn(_threadButton, 3);
        header.Children.Add(_threadButton);
        Grid.SetColumn(terminal, 4);
        header.Children.Add(terminal);
        Button menu = MenuButton();
        Grid.SetColumn(menu, 5);
        header.Children.Add(menu);
        Border bar = new Border { Child = header, BorderThickness = new Thickness(0, 0, 0, 1) }.Paint(Border.BorderBrushProperty, Palette.Stroke);
        if (Look.IsDesktop)
        {
            // The WPF app's header: a large title, the detail line, and text buttons; the menu stays in the list.
            _title.FontSize = 22;
            _title.TextTrimming = TextTrimming.None;
            _title.TextWrapping = TextWrapping.Wrap;
            _subtitle.FontSize = 14;
            header.Margin = new Thickness(Look.Space4 + 8, Look.Space4, Look.Space2, Look.Space2);
            terminal.Classes.Remove(Look.IconButton);
            terminal.Content = "Terminal";
            terminal.Width = double.NaN;
            terminal.Height = double.NaN;
            terminal.Padding = new Thickness(12, 6, 12, 6);
            menu.IsVisible = false;
            Button folder = new() { Content = "Ouvrir le dossier", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(folder, "Ouvre le dossier de l'onglet dans l'Explorateur");
            folder.Click += (_, _) => OpenTabFolder();
            _folderButton = folder;
            Grid.SetColumn(folder, 5);
            header.Children.Add(folder);
            bar.BorderThickness = new Thickness(0);
        }
        DockPanel.SetDock(bar, Dock.Top);
        _conversationPane.Children.Add(bar);

        _send.Click += async (_, _) => await SendAsync().ConfigureAwait(true);
        _prompt.TextChanged += (_, _) =>
        {
            UpdateSend();
            ShowSuggestion();
        };
        _prompt.AddHandler(KeyDownEvent, OnPromptKey, RoutingStrategies.Tunnel);
        _prompt.AddHandler(TextInputEvent, OnPromptTextInput, RoutingStrategies.Tunnel);
        _stop.Click += async (_, _) => await StopAsync().ConfigureAwait(true);
        // One rounded shape holds the field and its buttons, as in a messaging app: the ✦ menu on the left, which
        // also joins images, Stop then the round send button on the right.
        _star.VerticalAlignment = VerticalAlignment.Bottom;
        Grid row = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        row.Children.Add(_star);
        Grid.SetColumn(_prompt, 1);
        row.Children.Add(_prompt);
        Grid.SetColumn(_stop, 2);
        row.Children.Add(_stop);
        Grid.SetColumn(_send, 3);
        row.Children.Add(_send);
        Border input = new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(Look.RadiusLarge),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(Look.Space1, 0, 0, 0),
        }.Paint(Border.BackgroundProperty, Palette.Bubble).Paint(Border.BorderBrushProperty, Palette.Stroke);
        _prompt.GotFocus += (_, _) => input.Paint(Border.BorderBrushProperty, Palette.Accent);
        _prompt.LostFocus += (_, _) => input.Paint(Border.BorderBrushProperty, Palette.Stroke);
        StackPanel bottom = new() { MaxWidth = EntryView.ColumnWidth, Margin = new Thickness(Look.Space3, Look.Space1, Look.Space3, Look.Space2) };
        // The WPF app's activity line, on a phone too: a spinner, then the words in the secondary color.
        _activity.Margin = new Thickness(0);
        _activity.VerticalAlignment = VerticalAlignment.Center;
        _activityRow.Margin = new Thickness(Look.IsDesktop ? 14 : Look.Space1, 0, 0, 6);
        _activityRow.Children.Add(_activitySpinner);
        _activityRow.Children.Add(_activity.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        bottom.Children.Add(_activityRow);
        bottom.Children.Add(_agents);
        bottom.Children.Add(_promptCard);
        bottom.Children.Add(_thumbnails);
        bottom.Children.Add(input);
        bottom.Children.Add(_status.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        _clearField.Click += async (_, _) => await ClearFieldAsync().ConfigureAwait(true);
        bottom.Children.Add(_clearField);
        _takeSuggestion.Click += (_, _) => TakeSuggestion();
        bottom.Children.Add(_takeSuggestion);
        if (Look.IsDesktop)
        {
            _statusLine.Margin = new Thickness(2, 6, 0, 0);
        }
        else
        {
            // Below the field on a phone, small and a little faded: read at a glance, never in the way.
            _statusLine.FontSize = 11;
            _statusLine.Opacity = 0.8;
        }
        bottom.Children.Add(_statusLine.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        DockPanel.SetDock(bottom, Dock.Bottom);
        _conversationPane.Children.Add(bottom);

        _scroller.Content = _entries;
        // Under the handles and the bar of a finger's selection, which are there already.
        _messagesView.Children.Insert(0, _scroller);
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
            ScheduleBackfill();
        };
        _sticky.PointerPressed += (_, _) => _stickyTarget?.BringIntoView();
        _messagesView.Children.Add(_sticky);
        _messagesView.Children.Add(_copyNotice);
        _consignesSplitter.Paint(BackgroundProperty, Palette.Stroke);
        Grid.SetRow(_consignesSplitter, 1);
        Grid.SetRow(_messagesView, 2);
        _chatArea.Children.Add(_consignesSplitter);
        _chatArea.Children.Add(_messagesView);
        _conversationPane.Children.Add(_chatArea);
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
        Button button = Icons.Button(Icons.Menu, "Menu");
        button.Flyout = flyout;
        return button;
    }

    private void FillMenu(MenuFlyout flyout)
    {
        ConversationTab? tab = _selected is TabId selected && _current.TryGetValue(selected, out ConversationTab? found) ? found : null;
        flyout.Items.Clear();
        flyout.Items.Add(MenuEntry("Nouvel onglet", tab is not null, () => _ = RunWindowCommandAsync(services => services.Commands.OpenTabAsync(tab!.WindowId))));
        flyout.Items.Add(MenuEntry("Nouvelle fenêtre", true, () => _ = RunWindowCommandAsync(services => services.Commands.OpenWindowAsync())));
        string ollama = TabKindTraits.Ollama.ProgramName;
        if (_localModel)
        {
            flyout.Items.Add(MenuEntry("Nouvel onglet " + ollama, tab is not null, () => _ = RunWindowCommandAsync(services => services.Commands.OpenTabAsync(tab!.WindowId, TabKind.Ollama))));
            flyout.Items.Add(MenuEntry("Nouvelle fenêtre " + ollama, true, () => _ = RunWindowCommandAsync(services => services.Commands.OpenWindowAsync(TabKind.Ollama))));
        }
        flyout.Items.Add(new Separator());
        flyout.Items.Add(MenuEntry("Afficher le terminal", tab is not null, () => _ = OpenTerminalAsync()));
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
        MenuItem localModel = MenuEntry("Modèle local (" + ollama + ")", true, () =>
        {
            _localModel = !_localModel;
            SavePreferences();
        });
        localModel.ToggleType = MenuItemToggleType.CheckBox;
        localModel.IsChecked = _localModel;
        flyout.Items.Add(localModel);
        if (OperatingSystem.IsWindows())
        {
            flyout.Items.Add(MenuEntry("Consignes", true, () =>
            {
                if (_consignesButton.IsVisible)
                {
                    OpenConsignes();
                }
                else
                {
                    Launch(AppPaths.ConsignesExecutable);
                }
            }));
        }
        if (_localModel && _services?.Bench is not null)
        {
            flyout.Items.Add(MenuEntry("Banc d'avis", true, () => _ = OpenBenchAsync()));
        }
        flyout.Items.Add(new Separator());
        flyout.Items.Add(MenuEntry("Vérifier les mises à jour", true, () => _ = UpdateAsync()));
        flyout.Items.Add(MenuEntry("Mettre à jour ClaudeSessions", true, () => _ = UpdateClaudeSessionsAsync()));
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            flyout.Items.Add(MenuEntry("Quitter", true, () => desktop.Shutdown()));
        }
    }

    // The owner's own functions: each writes its command at the start of the field, to be finished and sent, except
    // going back, which opens its dialog. On a phone they come in a sheet from the bottom, as the phone's own
    // actions do; on a computer in a menu above the button, each with its icon and a line of explanation.
    private void ShowStarCommands()
    {
        if (!Look.IsDesktop)
        {
            _ = PickStarCommandAsync();
            return;
        }
        MenuFlyout flyout = new() { Placement = PlacementMode.TopEdgeAlignedLeft };
        foreach (StarCommand action in OfferedStarCommands)
        {
            StackPanel header = new() { Margin = new Thickness(0, 2, 0, 2) };
            header.Children.Add(new TextBlock { Text = action.Label, FontWeight = FontWeight.Medium });
            header.Children.Add(new TextBlock { Text = action.Detail, FontSize = Look.CaptionSize }.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
            MenuItem item = new() { Header = header, Icon = Icons.Of(action.Icon, 18), MinWidth = 320 };
            if (action.Command == StarCommands.Model)
            {
                _ = FillModelMenuAsync(item);
            }
            else
            {
                item.Click += (_, _) => _ = RunStarCommandAsync(action);
            }
            flyout.Items.Add(item);
        }
        flyout.ShowAt(_star);
    }

    // The models of the tab's program in a submenu, the current one ticked: Claude's at once, the local model's once
    // ClaudeSessions has asked its server.
    private async Task FillModelMenuAsync(MenuItem parent)
    {
        parent.Items.Add(new MenuItem { Header = "Chargement des modèles…", IsEnabled = false });
        IReadOnlyList<ModelChoice>? models = await ModelsAsync().ConfigureAwait(true);
        parent.Items.Clear();
        if (models is null or { Count: 0 })
        {
            parent.Items.Add(new MenuItem { Header = Wording.NoModels(models is null), IsEnabled = false });
            return;
        }
        foreach (ModelChoice model in models)
        {
            StackPanel header = new() { Margin = new Thickness(0, 2, 0, 2) };
            header.Children.Add(new TextBlock { Text = model.Label, FontWeight = FontWeight.Medium });
            if (model.Detail.Length > 0)
            {
                header.Children.Add(new TextBlock { Text = model.Detail, FontSize = Look.CaptionSize }.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
            }
            MenuItem item = new() { Header = header, ToggleType = MenuItemToggleType.Radio, IsChecked = model.Current, MinWidth = 240 };
            item.Click += (_, _) => _ = SwitchModelAsync(model);
            parent.Items.Add(item);
        }
    }

    // Claude's models from the aliases, the local model's from its server through ClaudeSessions.
    private async Task<IReadOnlyList<ModelChoice>?> ModelsAsync()
    {
        if (ShownTraits != TabKindTraits.Ollama)
        {
            return StarCommands.ClaudeModels(_shownModelId);
        }
        return _services is ConversationServices services ? await services.Commands.ListLocalModelsAsync().ConfigureAwait(true) : null;
    }

    // On a phone, the models in a second sheet, after the first one has closed.
    private async Task PickModelAsync()
    {
        IReadOnlyList<ModelChoice>? models = await ModelsAsync().ConfigureAwait(true);
        if (models is null or { Count: 0 })
        {
            _status.Text = Wording.NoModels(models is null);
            return;
        }
        StarCommand[] rows = [.. models.Select(model => new StarCommand(model.Label, Wording.ModelDetail(model), model.Current ? Icons.Check : Icons.Model, model.Name))];
        if (await ActionSheet.PickAsync(_root, "Modèle", rows).ConfigureAwait(true) is int index)
        {
            await SwitchModelAsync(models[index]).ConfigureAwait(true);
        }
    }

    // The program's own model command, sent alone, the draft left in the field.
    private Task SwitchModelAsync(ModelChoice model)
    {
        return SendAloneAsync(StarCommands.SwitchTo(ShownTraits, model));
    }

    // Joining images is offered only where this connection can send them and the tab's program reads them.
    private IReadOnlyList<StarCommand> OfferedStarCommands => StarCommands.Offered(ShownTraits, _services?.Images is not null);

    private async Task PickStarCommandAsync()
    {
        IReadOnlyList<StarCommand> offered = OfferedStarCommands;
        if (await ActionSheet.PickAsync(_root, "Mes fonctions", offered).ConfigureAwait(true) is int index)
        {
            // The sheet gone from the screen first, so that the dialog it leads to opens on a settled view.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            await RunStarCommandAsync(offered[index]).ConfigureAwait(true);
        }
    }

    private async Task RunStarCommandAsync(StarCommand action)
    {
        if (_selected is null)
        {
            return;
        }
        if (action.Command == StarCommands.Rewind)
        {
            await RewindAsync(null).ConfigureAwait(true);
            return;
        }
        if (action.Command == StarCommands.Attach)
        {
            await PickImagesAsync().ConfigureAwait(true);
            return;
        }
        if (action.Command == StarCommands.Clear)
        {
            await ClearConversationAsync().ConfigureAwait(true);
            return;
        }
        if (action.Command == StarCommands.Model)
        {
            await PickModelAsync().ConfigureAwait(true);
            return;
        }
        // A draft waiting in the field goes with the command, after it, rather than being lost.
        _prompt.Text = StarCommands.Prefill(action.Command, _prompt.Text);
        if (action.Sends)
        {
            await SendAsync().ConfigureAwait(true);
            return;
        }
        _prompt.CaretIndex = _prompt.Text.Length;
        _prompt.Focus();
    }

    // /clear starts a new conversation in the tab, the old one kept on disk for /resume: asked first, since a
    // stray press would lose the context, then sent alone, the draft left in the field.
    private async Task ClearConversationAsync()
    {
        if (!await ConfirmDialog.AskAsync(_root, Wording.ClearTitle, Wording.ClearQuestion, Wording.ClearYes).ConfigureAwait(true))
        {
            return;
        }
        await SendAloneAsync(StarCommands.Clear).ConfigureAwait(true);
    }

    // Sends a command by itself, then puts back the draft and the images waiting in the field.
    private async Task SendAloneAsync(string command)
    {
        string draft = _prompt.Text ?? "";
        List<Attachment> images = _images;
        _prompt.Text = command;
        _images = [];
        await SendAsync().ConfigureAwait(true);
        _prompt.Text = draft;
        _prompt.CaretIndex = draft.Length;
        _images = images;
        ShowThumbnails();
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

    // Opens the selected tab's folder in the Explorer, as « Ouvrir le dossier » of the WPF app.
    private void OpenTabFolder()
    {
        if (_services?.WindowsPathOf is not Func<string, string> windowsPathOf || _selected is not TabId tabId || !_current.TryGetValue(tabId, out ConversationTab? tab))
        {
            return;
        }
        try
        {
            using System.Diagnostics.Process? process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", windowsPathOf(tab.Cwd)) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _status.Text = "Le dossier n'a pas pu être ouvert : " + exception.Message;
        }
    }

    // Started in the installation folder, never in Conversations' own: a process standing in it would keep
    // Conversations from being replaced.
    // Reads the consignes on their timer, where they can be read: on the computer running ClaudeSessions.
    private void StartConsignes()
    {
        if (_services?.Consignes is null || _consignesTimer.IsEnabled)
        {
            return;
        }
        _consignesTimer.Start();
        _ = RefreshConsignesAsync();
    }

    private async Task RefreshConsignesAsync()
    {
        if (_readingConsignes || _services?.Consignes is not ConsigneDesk desk)
        {
            return;
        }
        _readingConsignes = true;
        try
        {
            _consignes = await desk.ReadAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The consignes read last stay until the folder can be read again.
        }
        finally
        {
            _readingConsignes = false;
        }
        PaintConsignes();
    }

    // The consignes of the selected tab: their count on the button, and the panel when open.
    private void PaintConsignes()
    {
        ConversationTab? tab = _selected is TabId selected && _current.TryGetValue(selected, out ConversationTab? found) ? found : null;
        if (_services?.Consignes is not ConsigneDesk desk || tab is null)
        {
            _consignesButton.IsVisible = false;
            return;
        }
        string id = tab.Id.ToString();
        Dictionary<string, Core.Consignes.Domain.TabInfo> tabs = new(StringComparer.Ordinal) { [id] = new Core.Consignes.Domain.TabInfo(tab.Title, true) };
        IReadOnlyList<Core.Consignes.Domain.TabGroup> groups = Core.Consignes.Application.ConsigneBoard.Build([.. _consignes.Where(consigne => consigne.TabId == id)], tabs, desk.State);
        int unread = ConsignesPanel.UnreadOf(groups);
        _consignesButton.IsVisible = true;
        _consignesButton.Content = unread > 0 ? $"Consignes ({unread})" : "Consignes";
        _consignesButton.FontWeight = unread > 0 ? FontWeight.SemiBold : FontWeight.Normal;
        if (unread > 0)
        {
            _consignesButton.Paint(ForegroundProperty, Palette.Accent);
        }
        else
        {
            _consignesButton.ClearValue(ForegroundProperty);
        }
        _consignesPanel?.Show(groups, tab.Title);
    }

    private void ToggleConsignes()
    {
        if (_consignesPanel is null)
        {
            OpenConsignes();
        }
        else
        {
            CloseConsignes();
        }
    }

    // Opens the selected tab's consignes over the upper half of its messages.
    private void OpenConsignes()
    {
        if (_consignesPanel is not null || _selected is not TabId tab || _services?.Consignes is not ConsigneDesk desk)
        {
            return;
        }
        ShowConversationPane();
        _openConsignes[tab] = new TabConsignes(new ConsignesPanel(desk, _root, PaintConsignes));
        ShowTabConsignes();
        PaintConsignes();
    }

    // Closes the selected tab's consignes; the other tabs keep theirs.
    private void CloseConsignes()
    {
        if (_selected is TabId tab)
        {
            _openConsignes.Remove(tab);
        }
        ShowTabConsignes();
    }

    // The consignes belong to their tab, as its conversation does: shown with it, open or closed as it was left,
    // the consigne chosen and the height given kept; those of a tab closed in ClaudeSessions are forgotten.
    private void ShowTabConsignes()
    {
        if (_consignesPanel is not null)
        {
            if (_openConsignes.Values.FirstOrDefault(open => open.Panel == _consignesPanel) is TabConsignes left)
            {
                left.Top = _chatArea.RowDefinitions[0].Height;
                left.Bottom = _chatArea.RowDefinitions[2].Height;
            }
            _chatArea.Children.Remove(_consignesPanel);
            _consignesPanel = null;
        }
        foreach (TabId gone in _openConsignes.Keys.Where(tab => !_current.ContainsKey(tab)).ToList())
        {
            _openConsignes.Remove(gone);
        }
        bool open = _selected is TabId selected && _openConsignes.ContainsKey(selected);
        if (open)
        {
            TabConsignes shown = _openConsignes[_selected!.Value];
            _consignesPanel = shown.Panel;
            _chatArea.Children.Add(_consignesPanel);
            _chatArea.RowDefinitions[0].Height = shown.Top;
            _chatArea.RowDefinitions[2].Height = shown.Bottom;
        }
        else
        {
            _chatArea.RowDefinitions[0].Height = new GridLength(0);
            _chatArea.RowDefinitions[2].Height = new GridLength(1, GridUnitType.Star);
        }
        _chatArea.RowDefinitions[1].Height = open ? GridLength.Auto : new GridLength(0);
        _consignesSplitter.IsVisible = open;
    }

    // A tab's open consignes: their panel, and the heights its splitter gave the consignes and the messages.
    private sealed class TabConsignes(ConsignesPanel panel)
    {
        public ConsignesPanel Panel { get; } = panel;

        public GridLength Top { get; set; } = new(1, GridUnitType.Star);

        public GridLength Bottom { get; set; } = new(1, GridUnitType.Star);
    }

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

    // Updates Conversations alone; ClaudeSessions and its sessions keep running, and update from their own menu.
    // On the PC, Conversations does it itself; from another device, ClaudeSessions checks, this view asks, and
    // ClaudeSessions compiles and has the installer replace the PC's Conversations.
    private async Task UpdateAsync()
    {
        if (_updating || _services is not ConversationServices services)
        {
            return;
        }
        _updating = true;
        try
        {
            if (services.IsLocal && OperatingSystem.IsWindows())
            {
                await UpdateHereAsync().ConfigureAwait(true);
                return;
            }
            _status.Text = "Vérification des mises à jour sur le PC…";
            UpdateStatus? status = await services.Commands.CheckUpdateAsync().ConfigureAwait(true);
            status = await FollowUpdateAsync(services, status, UpdateState.Checking).ConfigureAwait(true);
            if (status is not { State: UpdateState.Available } found)
            {
                _status.Text = Wording.Update(status);
                return;
            }
            if (!await ConfirmDialog.AskAsync(_root, "Mettre à jour Conversations ?", Wording.UpdateQuestion(found.Changes, found.UncommittedFiles, found.Head, onPc: true), "Mettre à jour").ConfigureAwait(true))
            {
                _status.Text = "";
                return;
            }
            status = await services.Commands.ApplyUpdateAsync(found.Head, UpdateTarget.Conversations).ConfigureAwait(true);
            if (status is null)
            {
                _status.Text = "Ce ClaudeSessions est trop ancien pour mettre à jour Conversations seule : mets-le à jour depuis son propre menu, sur le PC.";
                return;
            }
            _status.Text = Wording.Update(status, UpdateTarget.Conversations);
            status = await FollowUpdateAsync(services, status, UpdateState.Building).ConfigureAwait(true);
            _status.Text = Wording.Update(status, UpdateTarget.Conversations);
        }
        catch (IOException exception)
        {
            _status.Text = exception.Message;
        }
        finally
        {
            _updating = false;
        }
    }

    // ClaudeSessions updates every app of the PC, itself included, from here as from its own menu: it pulls and
    // compares, the yes is asked here with the sessions a restart would interrupt, then it compiles, quits for the
    // installer and comes back with its sessions, the bridge or the pipe dropping meanwhile.
    private async Task UpdateClaudeSessionsAsync()
    {
        if (_updating || _services is not ConversationServices services)
        {
            return;
        }
        _updating = true;
        try
        {
            _status.Text = "Vérification des mises à jour sur le PC…";
            UpdateStatus? status = await services.Commands.CheckUpdateAsync().ConfigureAwait(true);
            status = await FollowUpdateAsync(services, status, UpdateState.Checking).ConfigureAwait(true);
            if (status is not { State: UpdateState.Available } found)
            {
                _status.Text = Wording.Update(status);
                return;
            }
            if (!await ConfirmDialog.AskAsync(_root, "Mettre à jour ClaudeSessions ?", Wording.ClaudeSessionsUpdateQuestion(found), "Mettre à jour").ConfigureAwait(true))
            {
                _status.Text = "";
                return;
            }
            status = await services.Commands.ApplyUpdateAsync(found.Head, UpdateTarget.ClaudeSessions).ConfigureAwait(true);
            _status.Text = Wording.Update(status);
            status = await FollowUpdateAsync(services, status, UpdateState.Building).ConfigureAwait(true);
            // Once the build is done ClaudeSessions quits for the installer, and no longer answers until it is back.
            _status.Text = Wording.Update(status ?? UpdateStatus.Of(UpdateState.Installing));
        }
        catch (IOException)
        {
            _status.Text = Wording.Update(UpdateStatus.Of(UpdateState.Installing));
        }
        finally
        {
            _updating = false;
        }
    }

    // On the PC: pulls and compares in WSL, asks, publishes while the app keeps running, then quits and lets
    // install.ps1 replace Conversations alone and start it again, whatever version ClaudeSessions is.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task UpdateHereAsync()
    {
        if (SelfUpdater.Source is not InstallSource source)
        {
            _status.Text = "Cette installation ne vient pas d'un dépôt WSL : relance install.ps1 depuis le dépôt pour activer la mise à jour.";
            return;
        }
        string wsl = new AppSettings().WslExecutable;
        _status.Text = $"Vérification des mises à jour : git pull dans {source.RepoPath}…";
        (UpdateCheck? check, string failure) = await SelfUpdater.CheckAsync(wsl, source).ConfigureAwait(true);
        if (check is null)
        {
            _status.Text = "La vérification a échoué : " + Wording.Cut(failure, 600);
            return;
        }
        if (check.IsInstalled(SelfUpdater.InstalledRevision))
        {
            _status.Text = Wording.Update(UpdateStatus.Of(UpdateState.UpToDate) with { Head = check.Head });
            return;
        }
        if (!await ConfirmDialog.AskAsync(_root, "Mettre à jour Conversations ?", Wording.UpdateQuestion(check.Changes, check.UncommittedFiles, check.Head, onPc: false), "Mettre à jour").ConfigureAwait(true))
        {
            _status.Text = "";
            return;
        }
        _status.Text = "Compilation de la nouvelle version… (une minute ou deux)";
        WslRun build = await SelfUpdater.PublishAsync(wsl, source, conversationsOnly: true).ConfigureAwait(true);
        if (!build.Succeeded)
        {
            _status.Text = "La compilation a échoué ; Conversations garde sa version. " + Wording.Cut(build.Tail, 600);
            return;
        }
        if (SelfUpdater.StartInstaller(source, "Conversations", conversationsOnly: true) is string error)
        {
            _status.Text = "L'installeur n'a pas démarré ; Conversations garde sa version. " + error;
            return;
        }
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    // Reads where the update stands every two seconds while it stays at a step, ten minutes at most.
    private static async Task<UpdateStatus?> FollowUpdateAsync(ConversationServices services, UpdateStatus? status, UpdateState step)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (status?.State == step && System.Diagnostics.Stopwatch.GetElapsedTime(start) < TimeSpan.FromMinutes(10))
        {
            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(true);
            status = await services.Commands.ReadUpdateStatusAsync().ConfigureAwait(true);
        }
        return status;
    }

    // Ctrl+C copies what was selected in the conversation, wherever the focus is, unless it has its own selection.
    private async void OnCopyKey(object? sender, KeyEventArgs e)
    {
        if (!SpanSelection.IsCopy(e) || _selection.ToCopy(TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement()) is not string text)
        {
            return;
        }
        e.Handled = true;
        _copyNotice.Show(await Copying.ToClipboardAsync(this, text).ConfigureAwait(true));
    }

    // Ctrl and plus, minus or 0 zoom the whole view, as in the WPF app and ClaudeSessions' terminals.
    private void OnViewKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control)
        {
            return;
        }
        ZoomGesture? gesture = e.Key switch
        {
            Key.OemPlus or Key.Add => ZoomGesture.In,
            Key.OemMinus or Key.Subtract => ZoomGesture.Out,
            Key.D0 or Key.NumPad0 => ZoomGesture.Reset,
            _ => null,
        };
        if (gesture is ZoomGesture zoom)
        {
            ApplyZoom(ViewZoom.Next(_zoom, zoom));
            SavePreferences();
            e.Handled = true;
        }
    }

    // Ctrl and the wheel zoom too, before the conversation's scroller takes the wheel.
    private void OnViewWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Control && e.Delta.Y != 0)
        {
            ApplyZoom(ViewZoom.Next(_zoom, e.Delta.Y > 0 ? ZoomGesture.In : ZoomGesture.Out));
            SavePreferences();
            e.Handled = true;
        }
    }

    private void OnPinch(object? sender, PinchEventArgs e)
    {
        _pinchStart ??= _zoom;
        double zoom = ViewZoom.Pinched(_pinchStart.Value, e.Scale);
        if (zoom != _zoom)
        {
            ApplyZoom(zoom);
        }
        e.Handled = true;
    }

    private void OnPinchEnded(object? sender, PinchEndedEventArgs e)
    {
        if (_pinchStart is double start && start != _zoom)
        {
            SavePreferences();
        }
        _pinchStart = null;
    }

    private void ApplyZoom(double zoom)
    {
        _zoom = zoom;
        _zoomHost.LayoutTransform = new ScaleTransform(zoom, zoom);
    }

    private void SavePreferences()
    {
        _services?.Layout?.Save(new ConversationLayout(_zoom, _listWidth, _localModel));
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
            _layout.ColumnDefinitions[0].MinWidth = 0;
            _layout.ColumnDefinitions[0].MaxWidth = double.PositiveInfinity;
            _layout.ColumnDefinitions[1].Width = new GridLength(0);
            _layout.ColumnDefinitions[2].Width = new GridLength(0);
            _splitter.IsVisible = false;
            Grid.SetColumn(_conversationPane, 0);
            bool showConversation = _selected is not null && _conversationPane.IsVisible && !_listPane.IsVisible;
            _listPane.IsVisible = !showConversation;
            _conversationPane.IsVisible = showConversation;
            _back.IsVisible = true;
        }
        else
        {
            _layout.ColumnDefinitions[0].Width = new GridLength(_listWidth);
            _layout.ColumnDefinitions[0].MinWidth = ConversationLayout.MinListWidth;
            _layout.ColumnDefinitions[0].MaxWidth = ConversationLayout.MaxListWidth;
            _layout.ColumnDefinitions[1].Width = Look.IsDesktop ? GridLength.Auto : new GridLength(0);
            _layout.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
            _splitter.IsVisible = Look.IsDesktop;
            Grid.SetColumn(_conversationPane, 2);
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
        _tabSpinners.Clear();
        _tabBars.Clear();
        _tabIdleMarks.Clear();
        _tabContextDots.Clear();
        _windowMarks.Clear();
        if (tabs.Count == 0)
        {
            _tabList.Children.Add(EntryView.Secondary("Aucun onglet ouvert dans ClaudeSessions."));
        }
        foreach (IGrouping<int, ConversationTab> window in tabs.GroupBy(tab => tab.Window))
        {
            WindowId windowId = window.First().WindowId;
            if (Look.IsDesktop)
            {
                AddDesktopWindow(window.Key, windowId, [.. window]);
                continue;
            }
            // A discreet caption per window, as the sections of a settings page, that renames the window.
            Grid header = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(Look.Space2 + 2, Look.Space4, 0, Look.Space1) };
            header.Children.Add(new WindowHeader(window.Key, window.First().WindowName, typed => _ = RenameWindowAsync(windowId, typed), () => _ = AfterRenameAsync()));
            Button add = new() { Content = "+", FontSize = 18, Padding = new Thickness(10, 0, 10, 2) };
            add.Classes.Add(Look.TextButton);
            add.Paint(ForegroundProperty, Palette.Secondary);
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
            _selection.Forget();
            ShowEmpty("Cet onglet n'est plus ouvert.");
        }
        PaintTabs();
    }

    // On a computer, a window as a node of the WPF app's tree: a chevron folds it, its name renames it, « + » opens a
    // tab in it; folded, its header takes the most urgent color of its tabs and their spinner.
    private void AddDesktopWindow(int number, WindowId windowId, IReadOnlyList<ConversationTab> tabs)
    {
        bool folded = _foldedWindows.Contains(windowId);
        Button chevron = new() { Content = folded ? "›" : "⌄", FontSize = 13, Padding = new Thickness(6, 0, 6, 2), Width = 26, VerticalAlignment = VerticalAlignment.Center };
        chevron.Classes.Add(Look.TextButton);
        chevron.Paint(ForegroundProperty, Palette.Secondary);
        ToolTip.SetTip(chevron, folded ? "Déplier la fenêtre" : "Replier la fenêtre");
        chevron.Click += (_, _) =>
        {
            if (!_foldedWindows.Remove(windowId))
            {
                _foldedWindows.Add(windowId);
            }
            RebuildList([.. _current.Values]);
        };
        Spinner spinner = new(10) { Margin = new Thickness(0, 0, 6, 0), IsVisible = false };
        WindowHeader name = new(number, tabs[0].WindowName, typed => _ = RenameWindowAsync(windowId, typed), () => _ = AfterRenameAsync());
        Button add = new() { Content = "+", FontSize = 15, Padding = new Thickness(8, 0, 8, 1), VerticalAlignment = VerticalAlignment.Center };
        add.Classes.Add(Look.TextButton);
        add.Paint(ForegroundProperty, Palette.Secondary);
        ToolTip.SetTip(add, "Nouvel onglet dans cette fenêtre");
        add.Click += async (_, _) => await RunWindowCommandAsync(services => services.Commands.OpenTabAsync(windowId)).ConfigureAwait(true);
        Grid row = new() { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
        row.Children.Add(chevron);
        Grid.SetColumn(spinner, 1);
        row.Children.Add(spinner);
        Grid.SetColumn(name, 2);
        row.Children.Add(name);
        Grid.SetColumn(add, 3);
        row.Children.Add(add);
        Border frame = new() { Child = row, CornerRadius = new CornerRadius(4), Padding = new Thickness(0, 1, 0, 1), Margin = new Thickness(0, 4, 0, 1) };
        _tabList.Children.Add(frame);
        _windowMarks.Add(new WindowMarks(windowId, frame, spinner, [.. tabs.Select(tab => tab.Id)]));
        if (folded)
        {
            return;
        }
        foreach (ConversationTab tab in tabs)
        {
            Button button = TabButton(tab);
            _tabButtons[tab.Id] = button;
            _tabList.Children.Add(button);
        }
    }

    private Button TabButton(ConversationTab tab)
    {
        if (Look.IsDesktop)
        {
            return DesktopTabButton(tab);
        }
        StackPanel texts = new();
        texts.Children.Add(new TextBlock { Text = tab.Title, FontSize = Look.BodySize, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(new TextBlock { Text = Wording.FolderName(tab.Cwd), FontSize = Look.CaptionSize, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }.Paint(TextBlock.ForegroundProperty, Palette.Tertiary));
        TextBlock dot = new TextBlock { Text = "●", FontSize = 10, Width = 14, Margin = new Thickness(0, 5, 6, 0), VerticalAlignment = VerticalAlignment.Top, Tag = "dot" }.Paint(TextBlock.ForegroundProperty, Palette.Accent);
        DockPanel content = new();
        DockPanel.SetDock(dot, Dock.Left);
        content.Children.Add(dot);
        content.Children.Add(ContextDot(tab.Id));
        content.Children.Add(texts);
        Button button = new()
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(Look.Space2, Look.Space2, Look.Space3, Look.Space2),
            Margin = new Thickness(0, 1, 0, 1),
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(Look.RadiusMedium),
        };
        button.Click += async (_, _) => await SelectAsync(tab.Id).ConfigureAwait(true);
        return button;
    }

    // On a computer, the WPF app's row: one line, the mark then the title and the folder in small secondary type,
    // under its window, and a short accent bar at the left of the selected tab.
    private Button DesktopTabButton(ConversationTab tab)
    {
        Border bar = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0 }
            .Paint(Border.BackgroundProperty, Palette.Accent);
        IdleMark idle = new(12) { IsVisible = false };
        Spinner spinner = new(10) { HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };
        Panel mark = new() { Width = 16, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        mark.Children.Add(idle);
        mark.Children.Add(spinner);
        TextBlock title = new() { Text = tab.Title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        TextBlock folder = new TextBlock { Text = Wording.FolderName(tab.Cwd), FontSize = 11, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }
            .Paint(TextBlock.ForegroundProperty, Palette.Secondary);
        StackPanel texts = new() { Orientation = Orientation.Horizontal };
        texts.Children.Add(title);
        texts.Children.Add(folder);
        DockPanel content = new();
        DockPanel.SetDock(bar, Dock.Left);
        DockPanel.SetDock(mark, Dock.Left);
        content.Children.Add(bar);
        content.Children.Add(mark);
        content.Children.Add(ContextDot(tab.Id));
        content.Children.Add(texts);
        Button button = new()
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(4, 8, 6, 8),
            Margin = new Thickness(22, 0, 0, 1),
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(4),
        };
        _tabSpinners[tab.Id] = spinner;
        _tabBars[tab.Id] = bar;
        _tabIdleMarks[tab.Id] = idle;
        button.Click += async (_, _) => await SelectAsync(tab.Id).ConfigureAwait(true);
        return button;
    }

    // An orange dot at the right of a tab whose context is filling up, hidden until ClaudeSessions says so.
    private Avalonia.Controls.Shapes.Ellipse ContextDot(TabId tabId)
    {
        Avalonia.Controls.Shapes.Ellipse dot = new()
        {
            Width = 8,
            Height = 8,
            Fill = ContextDotBrush,
            Margin = new Thickness(Look.Space2, 0, Look.Space1, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
        };
        DockPanel.SetDock(dot, Dock.Right);
        _tabContextDots[tabId] = dot;
        return dot;
    }

    // ClaudeSessions' colors and working dot, as it publishes them; the selected tab is shaded otherwise.
    private void PaintTabs()
    {
        PaintWindows();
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
            TabMark tabMark = _published.TryGetValue(tabId, out TabState? state) ? state.Mark : TabMark.None;
            if (button.Content is DockPanel { Children: [TextBlock mark, ..] })
            {
                PaintMark(mark, tabMark);
            }
            // On a computer, the WPF app's marks: the spinner while the session works, the boxed ✳ while it waits, and a
            // bar for the selected tab.
            if (_tabSpinners.TryGetValue(tabId, out Spinner? spinner))
            {
                spinner.IsVisible = tabMark == TabMark.Working;
            }
            if (_tabIdleMarks.TryGetValue(tabId, out IdleMark? idle))
            {
                idle.IsVisible = tabMark == TabMark.Idle;
            }
            if (_tabBars.TryGetValue(tabId, out Border? bar))
            {
                bar.Opacity = tabId == _selected ? 1 : 0;
            }
            if (_tabContextDots.TryGetValue(tabId, out Avalonia.Controls.Shapes.Ellipse? contextDot))
            {
                contextDot.IsVisible = state is { ContextFilling: true };
                ToolTip.SetTip(contextDot, state?.ContextPercent is int percent ? $"Contexte rempli à {percent} %" : null);
            }
        }
    }

    // A folded window's header takes the most urgent color of its hidden tabs, orange before green, and their spinner.
    private void PaintWindows()
    {
        foreach (WindowMarks marks in _windowMarks)
        {
            bool folded = _foldedWindows.Contains(marks.Id);
            string[] colors = folded ? [.. marks.Tabs.Select(ColorOf).OfType<string>()] : [];
            string? color = colors.Contains(Palette.Approval) ? Palette.Approval : colors.FirstOrDefault();
            if (color is not null)
            {
                marks.Frame.Paint(Border.BackgroundProperty, color);
            }
            else
            {
                marks.Frame.ClearValue(Border.BackgroundProperty);
                marks.Frame.Background = Brushes.Transparent;
            }
            marks.Spinner.IsVisible = folded && marks.Tabs.Any(tabId => _published.TryGetValue(tabId, out TabState? state) && state.Mark == TabMark.Working);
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
            ShowSuggestion();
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
            ShownTraits.ProgramName,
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

    // What the program of the tab shown can do; Claude Code's when no tab is shown.
    private TabKindTraits ShownTraits => _selected is TabId shown && _current.TryGetValue(shown, out ConversationTab? tab) ? TabKindTraits.Of(tab.Kind) : TabKindTraits.Claude;

    private async Task SelectAsync(TabId tabId)
    {
        if (_selected is TabId previous)
        {
            _drafts[previous] = _prompt.Text ?? "";
            _draftImages[previous] = _images;
            KeepScroll(previous);
        }
        _selected = tabId;
        _selection.Forget();
        // A conversation shown is one about to be written to: its session starts at once if it sleeps.
        if (_services is ConversationServices services)
        {
            _ = services.Commands.WakeAsync(tabId);
        }
        _prompt.Text = _drafts.GetValueOrDefault(tabId, "");
        _images = _draftImages.GetValueOrDefault(tabId) ?? [];
        ShowThumbnails();
        // On a computer the field takes the keyboard, its caret after the draft; on a phone it would open the keyboard.
        if (!OperatingSystem.IsAndroid())
        {
            _prompt.Focus();
            _prompt.CaretIndex = _prompt.Text.Length;
        }
        _status.Text = "";
        _shownSession = null;
        _activity.IsVisible = false;
        _activityRow.IsVisible = false;
        _agents.Clear();
        _agentPanel?.Close();
        _stop.IsVisible = false;
        _clearField.IsVisible = false;
        _star.IsVisible = ShownTraits.HasStarCommands;
        _shownModelId = null;
        _threadButton.IsVisible = ShownTraits.HasThread;
        _compaction = null;
        _shownCompacting = false;
        _shownAwaits = false;
        ShowPromptCard(null);
        _ = RefreshPromptCardAsync();
        ShowConversationPane();
        MarkSeen();
        PaintTabs();
        ShowTabConsignes();
        PaintConsignes();
        if (_current.TryGetValue(tabId, out ConversationTab? tab))
        {
            // Never the previous tab's conversation under this one's title: empty, then the end, then the whole.
            ShowEmpty(EntryView.Skeleton());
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
            // While a rewind cuts the view, the end of the transcript would show the old branch.
            if (_selected == tab.Id && _shownSession != tab.Session && recent is { Entries.Count: > 0 } && !_rewinds.Holds(tab.Id))
            {
                ShowConversation(tab, recent, partial: true);
                ShowQueued(recent);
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
            CompactionSignal? compaction = await Task.Run(() => services.Compactions.ReadAsync(selected)).ConfigureAwait(true);
            if (_selected == selected)
            {
                _compaction = compaction;
                ShowConversation(tab, conversation, partial: false);
                ShowQueued(conversation);
                ShowStatusLine(statusLine);
                ShowActivity(conversation);
                await ShowAgentsAsync(selected, conversation).ConfigureAwait(true);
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

    // The subagents of the shown tab, read as little as their state allows.
    private async Task ShowAgentsAsync(TabId tabId, Conversation? conversation)
    {
        if (conversation is null || _services is not ConversationServices services)
        {
            _agents.Clear();
            return;
        }
        // Quiet tabs are left out of the published states: a tab missing from them no longer runs, unless none could be read.
        bool alive = _published.Count == 0 || (_published.TryGetValue(tabId, out TabState? state) && state.Mark != TabMark.None);
        IReadOnlyList<AgentRun> runs = await _agentTracker.UpdateAsync(services.Transcripts, conversation, alive, DateTimeOffset.UtcNow).ConfigureAwait(true);
        if (_selected == tabId)
        {
            _agents.Show(runs);
        }
    }

    // Shows a subagent's conversation over the view, read-only, until the user goes back.
    private void OpenAgent(string agentId)
    {
        if (_agentPanel is not null || _selected is not TabId tabId || _services is not ConversationServices services || !_current.TryGetValue(tabId, out ConversationTab? tab))
        {
            return;
        }
        SessionId session = tab.Session;
        AgentPanelHandle handle = AgentPanel.Show(_root, Wording.AgentHeader(tab.Title, _agentTracker.MetaOf(agentId), agentId), () => services.Transcripts.ReadAgentAsync(session, agentId));
        _agentPanel = handle;
        _ = handle.Closed.ContinueWith(_ => Dispatcher.UIThread.Post(() => _agentPanel = null), TaskScheduler.Default);
    }

    // Shows the thread of the tab's program over the view, as a subagent's conversation; a second click goes back.
    private void ToggleThread()
    {
        if (_agentPanel is AgentPanelHandle open)
        {
            open.Close();
            return;
        }
        if (_selected is not TabId tabId || _services is not ConversationServices services || !_current.TryGetValue(tabId, out ConversationTab? tab)
            || TabKindTraits.Of(tab.Kind).ThreadAgentId is not string thread)
        {
            return;
        }
        SessionId session = tab.Session;
        AgentPanelHandle handle = AgentPanel.Show(_root, $"Fil · {tab.Title}", () => services.Transcripts.ReadAgentAsync(session, thread));
        _agentPanel = handle;
        _threadButton.FontWeight = FontWeight.SemiBold;
        _ = handle.Closed.ContinueWith(_ => Dispatcher.UIThread.Post(() =>
        {
            _agentPanel = null;
            _threadButton.FontWeight = FontWeight.Normal;
        }), TaskScheduler.Default);
    }

    // The activity line of the shown tab; a compaction under way, which the transcript does not show, comes first.
    private void ShowActivity(Conversation? conversation)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        TurnProgress? progress = TurnActivity.Of(conversation, now);
        bool compacting = CompactionActivity.IsUnderWay(_compaction, conversation, now);
        _activity.IsVisible = compacting || progress is not null;
        _activityRow.IsVisible = _activity.IsVisible;
        if (compacting)
        {
            _activity.Text = Wording.Activity(_compaction!, now);
        }
        else if (progress is not null)
        {
            _activity.Text = Wording.Activity(progress, now);
        }
        // A dialog has its own buttons in the card: Stop is for a turn under way, not a compaction, which Escape may
        // not stop.
        _shownCompacting = compacting;
        _stop.IsVisible = progress is { AwaitsAnswer: false } && !compacting;
        ExpirePending();
        bool awaits = progress is { AwaitsAnswer: true };
        if (awaits != _shownAwaits)
        {
            _shownAwaits = awaits;
            PaintTabs();
        }
    }

    private void ShowStatusLine(StatusLine? statusLine)
    {
        _shownModelId = statusLine?.ModelId;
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
                    inlines.Add(new Run(Look.IsDesktop ? "  |  " : " · ") { Foreground = Faint(null) });
                }
                foreach (StatusPart part in segments[segment].Parts)
                {
                    inlines.Add(PartInline(part));
                }
            }
        }
        _statusLine.Inlines = inlines;
    }

    private Run TextInline(StatusPart part)
    {
        Run run = new(part switch { StatusText text => text.Text, StatusGauge gauge => gauge.Text, _ => "" });
        if (part.Color is StatusColor color)
        {
            run.Foreground = BrushOf(color);
        }
        return run;
    }

    // The WPF app's status line, on a phone too: gauges as pies, dim parts and separators faint.
    private Inline PartInline(StatusPart part)
    {
        return part switch
        {
            StatusGauge gauge => new InlineUIContainer(StatusPie.Of(gauge, part.Color is StatusColor color ? BrushOf(color) : SecondaryBrush())) { BaselineAlignment = BaselineAlignment.Center },
            StatusText { Dim: true } text => new Run(text.Text) { Foreground = Faint(text.Color) },
            StatusText text => TextInline(text),
            _ => new Run(),
        };
    }

    // The terminal's colors are chosen for a dark background: on a light one, a bright color such as yellow is
    // darkened, hue kept, until it reads as well as the secondary text.
    private SolidColorBrush BrushOf(StatusColor color)
    {
        double red = color.Red, green = color.Green, blue = color.Blue;
        double luminance = ((0.2126 * red) + (0.7152 * green) + (0.0722 * blue)) / 255;
        const double MaxOnLight = 0.42;
        if (ActualThemeVariant != Avalonia.Styling.ThemeVariant.Dark && luminance > MaxOnLight)
        {
            double scale = MaxOnLight / luminance;
            red *= scale;
            green *= scale;
            blue *= scale;
        }
        return new SolidColorBrush(Color.FromRgb((byte)red, (byte)green, (byte)blue));
    }

    private IBrush SecondaryBrush()
    {
        return this.TryFindResource(Palette.Secondary, ActualThemeVariant, out object? found) && found is IBrush brush ? brush : Brushes.Gray;
    }

    // The color at a little over half its strength, as the WPF app draws the separators and the dim parts.
    private IBrush Faint(StatusColor? color)
    {
        IBrush brush = color is StatusColor rgb ? BrushOf(rgb) : SecondaryBrush();
        return brush is ISolidColorBrush solid ? new SolidColorBrush(solid.Color, 0.55) : brush;
    }

    // Draws again only the entries that changed, usually the last one and the new ones. A partial conversation,
    // the end of the transcript, is drawn whole again once the whole one comes, its entries being numbered apart.
    private void ShowConversation(ConversationTab tab, Conversation? conversation, bool partial)
    {
        _title.Text = tab.Title;
        int prompts = conversation?.Entries.OfType<UserPrompt>().Count() ?? 0;
        // On a computer, the WPF app's detail line names the session too.
        string session = Look.IsDesktop ? $" · session {tab.Session.ToString()[..8]}" : "";
        _subtitle.Text = partial ? Wording.FolderName(tab.Cwd) + session : $"{Wording.FolderName(tab.Cwd)}{session} · {prompts} message{(prompts > 1 ? "s" : "")}";
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.Title = $"{tab.Title} — Conversations";
        }
        IReadOnlyList<ConversationEntry> entries = conversation?.Entries ?? [];
        if (!partial)
        {
            _readEntries = entries;
            entries = _rewinds.Apply(tab.Id, tab.Session, entries);
        }
        _shownList = entries;
        // The whole transcript after its end: the entries drawn from the end stay, renumbered from the end.
        bool joins = tab.Session == _shownSession && _shownPartial && !partial;
        int joined = joins ? Joined(entries) : -1;
        bool reset = tab.Session != _shownSession || entries.Count < _firstShown || (_shownPartial != partial && !joins)
            || (joins && (joined < 0 || joined < entries.Count - Wording.MaxEntries));
        _shownPartial = partial;
        if (reset)
        {
            Reset(tab.Session, entries.Count);
            _stickToBottom = true;
        }
        else if (joins)
        {
            _firstShown = joined;
            _floor = Math.Max(0, entries.Count - Wording.MaxEntries);
            ShowHiddenNotice();
        }
        // Only the entries that came since the last read fade in; a whole view drawn anew appears at once.
        bool changed = Update(entries, reset || joins ? int.MaxValue : _shownEntries);
        _shownEntries = entries.Count;
        if (joins && !reset)
        {
            OfferRewinds();
            Dispatcher.UIThread.Post(() =>
            {
                FillView();
                RestoreScroll();
            }, DispatcherPriority.Background);
        }
        ScheduleBackfill();
        if (!changed && !reset)
        {
            return;
        }
        SettlePending(entries);
        if (reset)
        {
            Dispatcher.UIThread.Post(Reveal, DispatcherPriority.Background);
        }
        else if (_stickToBottom)
        {
            Dispatcher.UIThread.Post(() => _scroller.ScrollToEnd(), DispatcherPriority.Background);
        }
    }

    // Only the last entries are drawn at first, hidden until they are in place; the older ones come when the user
    // scrolls up to them.
    private void Reset(SessionId session, int count)
    {
        _scroller.Opacity = 0;
        _shownSession = session;
        _entries.Children.Clear();
        _drawn.Clear();
        _sticky.IsVisible = false;
        _stickyPrompt = null;
        _empty = null;
        _hiddenNotice = null;
        _pending.Clear();
        _queuedBubbles.Clear();
        _shownQueued = [];
        _floor = Math.Max(0, count - Wording.MaxEntries);
        _firstShown = Math.Max(_floor, count - FirstBatch);
        ShowHiddenNotice();
    }

    // Where the first entry drawn from the end of the transcript sits in the whole one, or -1. That end may lag
    // behind the file, so the whole transcript can hold entries after its last one: the latest match wins. When the
    // first entry drawn was cut by the start of that end, the second one is looked for, and the first is let go for
    // the backfill to draw whole: a single change at the top would otherwise draw every entry again.
    private int Joined(IReadOnlyList<ConversationEntry> entries)
    {
        for (int reference = 0; reference < Math.Min(2, _drawn.Count); reference++)
        {
            for (int position = _firstShown + entries.Count - _shownEntries + reference; position >= _firstShown + reference; position--)
            {
                if (position < entries.Count && Wording.Signature(entries[position], Wording.IsFinal(entries, position)) == _drawn[reference].Signature)
                {
                    if (reference > 0)
                    {
                        _entries.Children.Remove(_drawn[0].Control);
                        _drawn.RemoveAt(0);
                    }
                    return position;
                }
            }
        }
        return -1;
    }

    // Says, at the top, that the oldest entries of a long transcript are not drawn. The end of a transcript, read
    // apart, does not know how many entries come before it.
    private void ShowHiddenNotice()
    {
        if (_hiddenNotice is not null)
        {
            _entries.Children.Remove(_hiddenNotice);
            _hiddenNotice = null;
        }
        if (_floor > 0 && !_shownPartial)
        {
            _hiddenNotice = EntryView.Secondary($"Les {_floor} premières entrées ne sont pas affichées ; elles restent dans le terminal.");
            _entries.Children.Insert(0, _hiddenNotice);
        }
    }

    // The questions drawn from the end of the transcript get their menu once the whole one has come.
    private void OfferRewinds()
    {
        for (int index = 0; index < _drawn.Count; index++)
        {
            if (_shownList[_firstShown + index] is UserPrompt prompt)
            {
                OfferRewind(_drawn[index].Control, _firstShown + index, prompt);
            }
        }
    }

    // Shows the conversation once in place: enough entries to fill the view twice, scrolled to the end, so that
    // nothing moves in sight.
    private void Reveal()
    {
        _scroller.UpdateLayout();
        FillView();
        if (!RestoreScroll())
        {
            _scroller.ScrollToEnd();
        }
        _scroller.UpdateLayout();
        _scroller.Opacity = 1;
    }

    // A conversation left scrolled up keeps its place: the entry at the top of the view and how far into it.
    // One left at the end forgets it, and comes back at the end.
    private void KeepScroll(TabId tab)
    {
        _scrollMarks.Remove(tab);
        if (_shownSession is null || _stickToBottom || _entries.TranslatePoint(default, _scroller) is not Point origin)
        {
            return;
        }
        for (int index = 0; index < _drawn.Count; index++)
        {
            Rect bounds = _drawn[index].Control.Bounds;
            if (origin.Y + bounds.Bottom > 0)
            {
                _scrollMarks[tab] = new ScrollMark(_drawn[index].Signature, _shownList.Count - 1 - (_firstShown + index), -(origin.Y + bounds.Top));
                return;
            }
        }
    }

    // Scrolls back to where the conversation shown was left, drawing older entries down to it. False when it has no
    // place kept or the entry is not drawn yet; a place found in the whole conversation is then forgotten, the end
    // of it read apart keeping it for the whole one.
    private bool RestoreScroll()
    {
        if (_selected is not TabId tab || !_scrollMarks.TryGetValue(tab, out ScrollMark? mark))
        {
            return false;
        }
        int target = MarkedEntry(mark);
        while (target >= 0 && _firstShown > target && CanDrawOlder)
        {
            DrawOlder();
        }
        if (target < _firstShown || target - _firstShown >= _drawn.Count)
        {
            return false;
        }
        if (!_shownPartial)
        {
            _scrollMarks.Remove(tab);
        }
        _scroller.UpdateLayout();
        Control entry = _drawn[target - _firstShown].Control;
        if (entry.TranslatePoint(default, _scroller) is not Point at)
        {
            return false;
        }
        _stickToBottom = false;
        _scroller.Offset = new Vector(_scroller.Offset.X, Math.Max(0, _scroller.Offset.Y + at.Y + mark.Offset));
        return true;
    }

    // The entry a place was kept at: the one with its signature nearest to the same distance from the end, or -1.
    private int MarkedEntry(ScrollMark mark)
    {
        int expected = _shownList.Count - 1 - mark.FromEnd;
        int found = -1;
        for (int position = _shownList.Count - 1; position >= _floor; position--)
        {
            if (Wording.Signature(_shownList[position], Wording.IsFinal(_shownList, position)) == mark.Signature
                && (found < 0 || Math.Abs(position - expected) < Math.Abs(found - expected)))
            {
                found = position;
            }
        }
        return found;
    }

    // Draws older entries until the view holds two screens, so that the first scroll up finds some.
    private void FillView()
    {
        _scroller.UpdateLayout();
        while (CanDrawOlder && _scroller.Extent.Height < _scroller.Viewport.Height * 2)
        {
            DrawOlder();
        }
    }

    private bool CanDrawOlder => _firstShown > _floor && _drawn.Count > 0;

    // Within a screen of the top of what is drawn. Not over the end of a transcript read apart, beyond filling the
    // view: its first entries may be cut, and the whole one comes soon.
    private bool NearTop => !_shownPartial && _scroller.Offset.Y < _scroller.Viewport.Height;

    private void ScheduleBackfill()
    {
        if (!_backfillPosted && CanDrawOlder && NearTop)
        {
            _backfillPosted = true;
            Dispatcher.UIThread.Post(Backfill, DispatcherPriority.Background);
        }
    }

    // While the user scrolls up near the top, a batch of older entries at a time.
    private void Backfill()
    {
        _backfillPosted = false;
        if (CanDrawOlder && NearTop)
        {
            DrawOlder();
            ScheduleBackfill();
        }
    }

    // Draws older entries above the first one drawn, for a share of a frame's time rather than a count, since an
    // entry may be a long code block or a group of tools. Then moves the view by the height added, so that what is
    // in sight stays in place.
    private void DrawOlder()
    {
        Control anchor = _drawn[0].Control;
        _scroller.UpdateLayout();
        Point? before = anchor.TranslatePoint(default, _scroller);
        int at = _hiddenNotice is null ? 0 : 1;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        do
        {
            int index = --_firstShown;
            bool final = Wording.IsFinal(_shownList, index);
            Control control = EntryView.Of(_shownList[index], final, final ? Wording.QuestionOf(_shownList, index) : null);
            if (_shownList[index] is UserPrompt prompt && !_shownPartial)
            {
                OfferRewind(control, index, prompt);
            }
            _entries.Children.Insert(at, control);
            _drawn.Insert(0, (Wording.Signature(_shownList[index], final), control));
        }
        while (_firstShown > _floor && System.Diagnostics.Stopwatch.GetElapsedTime(start) < BatchBudget);
        _scroller.UpdateLayout();
        if (before is Point from && anchor.TranslatePoint(default, _scroller) is Point to)
        {
            _scroller.Offset = new Vector(_scroller.Offset.X, _scroller.Offset.Y + to.Y - from.Y);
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

    private bool Update(IReadOnlyList<ConversationEntry> entries, int fadeFrom)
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
        foreach (PendingMessage pending in _pending)
        {
            _entries.Children.Remove(pending.Bubble);
        }
        for (int index = _firstShown + first; index < entries.Count; index++)
        {
            bool final = Wording.IsFinal(entries, index);
            Control control = EntryView.Of(entries[index], final, final ? Wording.QuestionOf(entries, index) : null);
            if (entries[index] is UserPrompt prompt && !_shownPartial)
            {
                OfferRewind(control, index, prompt);
            }
            // A message sent from here replaces its pending copy in place: fading it would make it blink.
            if (index >= fadeFrom && !(entries[index] is UserPrompt && _pending.Count > 0))
            {
                control.Classes.Add(Look.Arriving);
            }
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
        ShowEmpty(EntryView.Secondary(text));
    }

    // In place of the conversation: a sentence, or the shapes standing for one being read.
    private void ShowEmpty(Control placeholder)
    {
        _title.Text = "";
        _subtitle.Text = "";
        _entries.Children.Clear();
        _drawn.Clear();
        _hiddenNotice = null;
        _scroller.Opacity = 1;
        _shownSession = null;
        _sticky.IsVisible = false;
        _stickyPrompt = null;
        _empty = placeholder;
        _entries.Children.Add(_empty);
    }

    private void OnPromptKey(object? sender, KeyEventArgs e)
    {
        if (_services?.VoiceTyping is IVoiceTyping voice && HandleVoiceTypingKey(voice, e))
        {
            return;
        }
        if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.None && TakeSuggestion())
        {
            e.Handled = true;
            return;
        }
        // On a phone, the keyboard's Enter writes a new line; the button sends.
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !OperatingSystem.IsAndroid())
        {
            e.Handled = true;
            _ = SendAsync();
        }
        else if ((e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control) || (e.Key == Key.Insert && e.KeyModifiers == KeyModifiers.Shift))
        {
            e.Handled = true;
            _ = PasteAsync();
        }
    }

    // The prompt Claude Code suggests in the selected tab's empty field, null when it suggests none.
    private string? Suggestion()
    {
        return _selected is TabId tabId && _published.TryGetValue(tabId, out TabState? state) && state.Mark == TabMark.Idle ? state.Suggestion : null;
    }

    // Shows the suggestion faint in the empty field, where the terminal shows it, with the button that takes it.
    private void ShowSuggestion()
    {
        string? suggestion = string.IsNullOrEmpty(_prompt.Text) ? Suggestion() : null;
        _prompt.PlaceholderText = suggestion ?? Wording.WriteToSession;
        _takeSuggestion.IsVisible = suggestion is not null;
    }

    // Puts the suggestion in the empty field, without sending it, so that it can be changed first.
    private bool TakeSuggestion()
    {
        if (!string.IsNullOrEmpty(_prompt.Text) || Suggestion() is not string suggestion)
        {
            return false;
        }
        _prompt.Text = suggestion;
        _prompt.CaretIndex = suggestion.Length;
        _prompt.Focus();
        return true;
    }

    // Space in the empty field turns Windows' voice typing on, as in Claude Code and the WPF app; it stays on after a
    // send, until Space is pressed again. Escape closes Windows' panel, which this view then forgets.
    private bool HandleVoiceTypingKey(IVoiceTyping voice, KeyEventArgs e)
    {
        if (VoiceTypingKeys.Toggles(e.Key == Key.Space, e.KeyModifiers != KeyModifiers.None, string.IsNullOrEmpty(_prompt.Text), voice.IsOn))
        {
            voice.Toggle();
            _status.Text = voice.IsOn
                ? "Saisie vocale activée : parle, puis Entrée pour envoyer. Espace pour l'arrêter."
                : "Saisie vocale arrêtée.";
            _swallowSpace = true;
            e.Handled = true;
            return true;
        }
        if (e.Key == Key.Escape && voice.IsOn)
        {
            voice.Forget();
            _status.Text = "Saisie vocale arrêtée.";
        }
        return false;
    }

    // The space of the key that toggled voice typing never reaches the field, even when the text comes apart from
    // the key.
    private void OnPromptTextInput(object? sender, TextInputEventArgs e)
    {
        if (_swallowSpace && e.Text == " ")
        {
            e.Handled = true;
        }
        _swallowSpace = false;
    }

    private async Task SendAsync()
    {
        string text = (_prompt.Text ?? "").Trim();
        if (_sending || (text.Length == 0 && _images.Count == 0) || _selected is not TabId tabId || _services is not ConversationServices services)
        {
            return;
        }
        if (text is "/rewind" or "/checkpoint" && _images.Count == 0 && ShownTraits.CanRewind)
        {
            _prompt.Text = "";
            await RewindAsync(null).ConfigureAwait(true);
            return;
        }
        // The transcript shows a question or a plan waiting: Enter would answer it with the message, even when the
        // hook did not offer it. The draft stays in the field.
        if (_shownAwaits)
        {
            _status.Text = Wording.QuestionWaits;
            return;
        }
        bool follow = false;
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
            // Counted before sending: the transcript may record the message, and the view draw it, before the answer.
            int entriesAtSend = _shownEntries;
            PromptOutcome outcome = await services.Commands.SendPromptAsync(tabId, text).ConfigureAwait(true);
            _status.Text = Wording.Sent(outcome);
            _clearField.IsVisible = (outcome is PromptOutcome.FieldNotEmpty or PromptOutcome.NotSubmitted) && ShownTraits.CanRefuseFilledField;
            if (outcome is PromptOutcome.Sent or PromptOutcome.SentToMenu)
            {
                _prompt.Text = "";
                _drafts.Remove(tabId);
                _images = [];
                _draftImages.Remove(tabId);
                ShowThumbnails();
                if (outcome == PromptOutcome.Sent && !text.StartsWith('/'))
                {
                    ShowPending(tabId, text, entriesAtSend);
                }
                if (outcome == PromptOutcome.SentToMenu)
                {
                    _ = OpenTerminalAsync();
                }
                follow = true;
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
        // Once ClaudeSessions took the message, the next one can be written and sent while this one is followed.
        if (follow)
        {
            await FollowSentAsync(tabId).ConfigureAwait(true);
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
            await AddImageFileAsync(file).ConfigureAwait(true);
        }
        ShowThumbnails();
        UpdateSend();
    }

    // Ctrl+V with an image in the clipboard, a screenshot or image files copied, joins them as the paper clip does;
    // anything else is pasted in the field as usual.
    private async Task PasteAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }
        IStorageItem[]? items = await clipboard.TryGetFilesAsync().ConfigureAwait(true);
        IStorageFile[] images = [.. (items ?? []).OfType<IStorageFile>().Where(file => ImageExtensions.Contains(Path.GetExtension(file.Name)))];
        if (images.Length > 0)
        {
            foreach (IStorageFile file in images)
            {
                await AddImageFileAsync(file).ConfigureAwait(true);
            }
        }
        else if (items is not { Length: > 0 } && await clipboard.TryGetBitmapAsync().ConfigureAwait(true) is Bitmap bitmap)
        {
            using (bitmap)
            {
                using MemoryStream png = new();
                bitmap.Save(png, new PngBitmapEncoderOptions());
                AddImage("L'image collée", png.ToArray());
            }
        }
        else
        {
            _prompt.Paste();
            return;
        }
        ShowThumbnails();
        UpdateSend();
    }

    private async Task AddImageFileAsync(IStorageFile file)
    {
        try
        {
            using MemoryStream copy = new();
            await using (Stream stream = await file.OpenReadAsync().ConfigureAwait(true))
            {
                await stream.CopyToAsync(copy).ConfigureAwait(true);
            }
            AddImage(file.Name, copy.ToArray());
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

    // Checks an image's format and size, then keeps it with a thumbnail; the caller shows the thumbnails.
    private void AddImage(string name, byte[] data)
    {
        string? extension = ImagePrompt.ExtensionOf(data);
        if (extension is null)
        {
            _status.Text = $"{name} : format non pris en charge (PNG, JPEG, GIF, WebP ou BMP).";
            return;
        }
        if (data.Length > Adapters.Bridge.BridgeServer.MaxImageBytes)
        {
            _status.Text = $"{name} dépasse {Adapters.Bridge.BridgeServer.MaxImageBytes / 1024 / 1024} Mo.";
            return;
        }
        using MemoryStream decode = new(data);
        _images = [.. _images, new Attachment(data, extension, Bitmap.DecodeToHeight(decode, 72))];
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
    private void ShowPending(TabId tabId, string text, int entriesAtSend)
    {
        // Already drawn from the transcript while the answer came: no grey copy under it.
        if (_selected == tabId && Recorded(_shownList, text, entriesAtSend))
        {
            return;
        }
        Border bubble = EntryView.Bubble(text, pending: true);
        _pending.Add(new PendingMessage(tabId, text, entriesAtSend, bubble, Stopwatch.GetTimestamp()));
        _entries.Children.Add(bubble);
        _stickToBottom = true;
        Dispatcher.UIThread.Post(() => _scroller.ScrollToEnd(), DispatcherPriority.Background);
    }

    // Keeps the pending messages last while new entries are drawn, and drops each one once its prompt shows up, or
    // when another tab is shown.
    private void SettlePending(IReadOnlyList<ConversationEntry> entries)
    {
        for (int index = _pending.Count - 1; index >= 0; index--)
        {
            PendingMessage pending = _pending[index];
            _entries.Children.Remove(pending.Bubble);
            if (pending.Tab != _selected || Recorded(entries, pending.Text, pending.EntriesAtSend))
            {
                _pending.RemoveAt(index);
            }
        }
        foreach (PendingMessage pending in _pending)
        {
            _entries.Children.Add(pending.Bubble);
        }
        PlaceQueuedLast();
    }

    // Draws the messages waiting in Claude Code's queue, typed here or in the terminal, after everything else; a
    // message sent from here that reached the queue leaves its grey copy for the queued one.
    private void ShowQueued(Conversation? conversation)
    {
        IReadOnlyList<string> queued = TurnActivity.QueuedMessages(conversation, DateTimeOffset.UtcNow);
        if (queued.SequenceEqual(_shownQueued))
        {
            return;
        }
        _shownQueued = queued;
        foreach (Control bubble in _queuedBubbles)
        {
            _entries.Children.Remove(bubble);
        }
        _queuedBubbles.Clear();
        for (int index = _pending.Count - 1; index >= 0; index--)
        {
            if (queued.Any(text => ImagePrompt.SameMessage(text, _pending[index].Text)))
            {
                _entries.Children.Remove(_pending[index].Bubble);
                _pending.RemoveAt(index);
            }
        }
        _queuedBubbles.AddRange(queued.Select(EntryView.QueuedBubble));
        PlaceQueuedLast();
        if (_stickToBottom && queued.Count > 0)
        {
            Dispatcher.UIThread.Post(() => _scroller.ScrollToEnd(), DispatcherPriority.Background);
        }
    }

    // Puts the queued messages back at the end, after the entries and the messages just sent.
    private void PlaceQueuedLast()
    {
        foreach (Control bubble in _queuedBubbles)
        {
            _entries.Children.Remove(bubble);
            _entries.Children.Add(bubble);
        }
    }

    // Whether a message sent shows among the prompts recorded since it left. A rewind may have made the conversation
    // shorter than when the message left: then any prompt counts.
    private static bool Recorded(IReadOnlyList<ConversationEntry> entries, string text, int entriesAtSend)
    {
        int from = entries.Count >= entriesAtSend ? entriesAtSend : 0;
        return entries.Skip(from).OfType<UserPrompt>().Any(prompt => ImagePrompt.SameMessage(prompt.Text, text));
    }

    // A message still missing a while after it left, with Claude idle, did not reach the session: the line under the
    // field says so, rather than a grey bubble staying forever.
    private void ExpirePending()
    {
        for (int index = _pending.Count - 1; index >= 0; index--)
        {
            PendingMessage pending = _pending[index];
            if (Stopwatch.GetElapsedTime(pending.SentAt) > PendingPatience && !_activity.IsVisible)
            {
                _entries.Children.Remove(pending.Bubble);
                _pending.RemoveAt(index);
                _status.Text = Wording.NotArrived(pending.Text);
            }
        }
    }

    // A message sent but not yet seen in the transcript, with its bubble and when it left.
    private sealed record PendingMessage(TabId Tab, string Text, int EntriesAtSend, Control Bubble, long SentAt);

    private async Task FollowSentAsync(TabId tabId)
    {
        for (int round = 0; round < FollowRounds && _selected == tabId; round++)
        {
            await RefreshConversationAsync().ConfigureAwait(true);
            if (_pending.Count == 0 && round > 0)
            {
                return;
            }
            await Task.Delay(FollowDelay).ConfigureAwait(true);
        }
    }

    // Shows ollama-local's bench of second opinions over the view, until it is closed; only with the local model on.
    private async Task OpenBenchAsync()
    {
        if (_benchOpen || !_localModel || _services?.Bench is not Adapters.Bench.BenchSource bench)
        {
            return;
        }
        _benchOpen = true;
        try
        {
            await BenchPanel.ShowAsync(_root, bench).ConfigureAwait(true);
        }
        finally
        {
            _benchOpen = false;
        }
    }

    // Shows the screen of the shown tab's terminal over the view, with the keys of a menu, until it is closed.
    private async Task OpenTerminalAsync()
    {
        if (_terminalOpen || _selected is not TabId tabId || _services is not ConversationServices services)
        {
            return;
        }
        _terminalOpen = true;
        try
        {
            string title = _current.TryGetValue(tabId, out ConversationTab? tab) ? tab.Title : "";
            await TerminalPanel.ShowAsync(
                _root,
                title,
                () => services.Commands.ReadScreenAsync(tabId),
                key => services.Commands.SendKeyAsync(tabId, key),
                text => services.Commands.TypeAsync(tabId, text)).ConfigureAwait(true);
        }
        finally
        {
            _terminalOpen = false;
        }
    }

    // Empties the field of the shown tab's terminal, which kept a message from going; the draft stays here, to send again.
    private async Task ClearFieldAsync()
    {
        if (_selected is not TabId tabId || _services is not ConversationServices services)
        {
            return;
        }
        try
        {
            PromptOutcome outcome = await services.Commands.SendKeyAsync(tabId, SessionKey.ClearField).ConfigureAwait(true);
            _clearField.IsVisible = outcome != PromptOutcome.Sent;
            _status.Text = outcome == PromptOutcome.Sent ? "Le champ du terminal est vidé : renvoie ton message." : Wording.Sent(outcome);
        }
        catch (IOException exception)
        {
            _status.Text = exception.Message;
        }
    }

    // Sends Escape to the shown tab's session, which interrupts Claude as in the terminal.
    private async Task StopAsync()
    {
        if (_selected is not TabId tabId || _services is not ConversationServices services)
        {
            return;
        }
        try
        {
            _status.Text = Wording.Stopped(await services.Commands.SendKeyAsync(tabId, SessionKey.Escape).ConfigureAwait(true));
        }
        catch (IOException exception)
        {
            _status.Text = exception.Message;
        }
    }

    // A long press, or a right click, on one of the user's messages offers to go back to before it.
    private void OfferRewind(Control bubble, int entry, UserPrompt prompt)
    {
        MenuItem rewind = new() { Header = "Revenir à avant ce message…" };
        rewind.Click += async (_, _) => await RewindAsync(entry).ConfigureAwait(true);
        MenuItem copy = new() { Header = "Copier le message" };
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(prompt.Text.Trim()).ConfigureAwait(true);
            }
        };
        // Under the bubble, against its right edge, as the bubble itself sits.
        MenuFlyout menu = new() { Items = { copy }, Placement = PlacementMode.BottomEdgeAlignedRight };
        if (ShownTraits.CanRewind)
        {
            menu.Items.Insert(0, rewind);
        }
        bubble.ContextFlyout = menu;
        SpanSelection.KeepMenu(bubble);
        if (bubble is Border { Child: Control text })
        {
            text.ContextFlyout = menu;
        }
    }

    // Asks where to go back to and what to restore, then has ClaudeSessions drive the /rewind menu of the session.
    // The transcript keeps the old branch until the next message, so the view cuts it itself meanwhile.
    private async Task RewindAsync(int? entry)
    {
        if (_selected is not TabId tabId || !_current.TryGetValue(tabId, out ConversationTab? tab) || _services is not ConversationServices services)
        {
            return;
        }
        // A refusal opens a dialog too, as the choice would have: a line under the field went unseen.
        const string Title = "Revenir en arrière";
        if (_shownPartial || _shownSession != tab.Session)
        {
            await ConfirmDialog.TellAsync(_root, Title, "La conversation se charge encore ; réessaie dans un instant.").ConfigureAwait(true);
            return;
        }
        List<(int Entry, UserPrompt Prompt)> prompts = [.. RewindCuts.PromptsOf(_shownList)];
        if (prompts.Count == 0)
        {
            await ConfirmDialog.TellAsync(_root, Title, "Cette conversation n'a aucun message où revenir.").ConfigureAwait(true);
            return;
        }
        if (_shownCompacting)
        {
            await ConfirmDialog.TellAsync(_root, Title, "Compaction en cours : attends qu'elle finisse avant de revenir en arrière.").ConfigureAwait(true);
            return;
        }
        if (_stop.IsVisible)
        {
            if (await ConfirmDialog.AskAsync(_root, Title, "Claude travaille. Arrête-le, puis reviens en arrière une fois le tour interrompu.", "Arrêter Claude").ConfigureAwait(true))
            {
                await StopAsync().ConfigureAwait(true);
            }
            return;
        }
        int selected = entry is int wanted ? prompts.FindIndex(prompt => prompt.Entry == wanted) : prompts.Count - 1;
        (int Index, RewindMode Mode)? choice = await RewindDialog.AskAsync(_root, [.. prompts.Select(prompt => prompt.Prompt)], selected < 0 ? prompts.Count - 1 : selected).ConfigureAwait(true);
        if (choice is not (int chosen, RewindMode mode) || _selected != tabId)
        {
            return;
        }
        UserPrompt target = prompts[chosen].Prompt;
        _status.Text = "Retour en arrière…";
        RewindOutcome outcome;
        try
        {
            outcome = await services.Commands.RewindAsync(tabId, target.Text, prompts.Count - chosen, mode).ConfigureAwait(true);
        }
        catch (IOException exception)
        {
            _status.Text = exception.Message;
            return;
        }
        _status.Text = Wording.Rewound(outcome, mode);
        if (outcome != RewindOutcome.Done || mode == RewindMode.Code)
        {
            return;
        }
        _rewinds.Record(tabId, tab.Session, prompts[chosen].Entry, _readEntries);
        if (_selected == tabId && (_prompt.Text ?? "").Trim().Length == 0)
        {
            _prompt.Text = target.Text;
            _prompt.CaretIndex = _prompt.Text.Length;
        }
        await RefreshConversationAsync().ConfigureAwait(true);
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
        return _tabList.GetLogicalDescendants().OfType<WindowHeader>().Any(header => header.IsEditing);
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
