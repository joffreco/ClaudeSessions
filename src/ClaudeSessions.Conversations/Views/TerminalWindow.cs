using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;
using ClaudeSessions.Ui;

namespace ClaudeSessions.Conversations.Views;

/// <summary>
/// The screen of a tab's terminal, read again every moment, with the keys a menu of Claude Code needs:
/// <c>/usage</c>, <c>/model</c>, <c>/config</c> or <c>/resume</c> are answered from here. The arrows, Enter, Escape,
/// Tab and the characters typed in the window go to the terminal; « Afficher dans ClaudeSessions » shows the tab
/// itself.
/// </summary>
internal sealed class TerminalWindow : Window
{
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(500);

    private readonly ISessionCommands _commands;
    private readonly TabId _tabId;
    private readonly TextBlock _screen = new() { FontFamily = MarkdownDocumentBuilder.CodeFont, FontSize = 14, TextWrapping = TextWrapping.NoWrap };
    private readonly ScrollViewer _scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly DispatcherTimer _timer;
    private bool _reading;

    private TerminalWindow(ISessionCommands commands, TabId tabId, string title)
    {
        _commands = commands;
        _tabId = tabId;
        Title = "Terminal · " + title;
        Width = 900;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(StyleProperty, typeof(Window));
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _scroller.Content = new Viewbox { Child = _screen, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

        WrapPanel keys = new() { Margin = new Thickness(0, 10, 0, 0) };
        foreach ((string label, SessionKey key) in new[]
        {
            ("↑", SessionKey.Up), ("↓", SessionKey.Down), ("←", SessionKey.Left), ("→", SessionKey.Right),
            ("Entrée", SessionKey.Enter), ("Échap", SessionKey.Escape), ("Tab", SessionKey.Tab), ("⇧Tab", SessionKey.ShiftTab), ("⌫", SessionKey.Backspace),
        })
        {
            Button button = new() { Content = label, MinWidth = 48, Margin = new Thickness(0, 0, 6, 6), Focusable = false };
            button.Click += async (_, _) => await SendAsync(() => _commands.SendKeyAsync(_tabId, key)).ConfigureAwait(true);
            keys.Children.Add(button);
        }
        Button show = new() { Content = "Afficher dans ClaudeSessions", Margin = new Thickness(12, 0, 0, 6), Focusable = false };
        show.Click += async (_, _) => await _commands.ShowTabAsync(_tabId).ConfigureAwait(true);
        keys.Children.Add(show);
        TextBlock hint = new() { Text = "Les flèches, Entrée, Échap, Tab et les caractères tapés dans cette fenêtre vont au terminal.", FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        StackPanel bottom = new();
        bottom.Children.Add(keys);
        bottom.Children.Add(hint);
        bottom.Children.Add(_status);
        DockPanel content = new() { Margin = new Thickness(16) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        content.Children.Add(bottom);
        Border frame = new() { Child = _scroller, Padding = new Thickness(10), CornerRadius = new CornerRadius(6) };
        frame.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        content.Children.Add(frame);
        Content = content;

        _timer = new DispatcherTimer { Interval = Period };
        _timer.Tick += async (_, _) => await RefreshAsync().ConfigureAwait(true);
        Loaded += async (_, _) =>
        {
            _timer.Start();
            await RefreshAsync().ConfigureAwait(true);
        };
        Closed += (_, _) => _timer.Stop();
        PreviewKeyDown += OnKey;
        TextInput += async (_, e) =>
        {
            if (e.Text.Length > 0 && !char.IsControl(e.Text[0]))
            {
                e.Handled = true;
                await SendAsync(() => _commands.TypeAsync(_tabId, e.Text)).ConfigureAwait(true);
            }
        };
    }

    /// <summary>Opens the window of a tab's terminal, or brings it forward when open.</summary>
    /// <param name="owner">The window that asks.</param>
    /// <param name="commands">The commands to ClaudeSessions.</param>
    /// <param name="tabId">The tab.</param>
    /// <param name="title">The tab's title.</param>
    /// <param name="open">The window already open, if any.</param>
    /// <returns>The window shown.</returns>
    public static TerminalWindow Show(Window owner, ISessionCommands commands, TabId tabId, string title, TerminalWindow? open)
    {
        if (open is { IsLoaded: true } && open._tabId == tabId)
        {
            open.Activate();
            return open;
        }
        open?.Close();
        TerminalWindow window = new(commands, tabId, title) { Owner = owner };
        window.Show();
        return window;
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        SessionKey? key = e.Key switch
        {
            Key.Up => SessionKey.Up,
            Key.Down => SessionKey.Down,
            Key.Left => SessionKey.Left,
            Key.Right => SessionKey.Right,
            Key.Enter => SessionKey.Enter,
            Key.Escape => SessionKey.Escape,
            Key.Tab when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) => SessionKey.ShiftTab,
            Key.Tab => SessionKey.Tab,
            Key.Back => SessionKey.Backspace,
            _ => null,
        };
        if (key is SessionKey pressed)
        {
            e.Handled = true;
            await SendAsync(() => _commands.SendKeyAsync(_tabId, pressed)).ConfigureAwait(true);
        }
    }

    private async Task SendAsync(Func<Task<PromptOutcome>> action)
    {
        PromptOutcome outcome = await action().ConfigureAwait(true);
        _status.Text = outcome == PromptOutcome.Sent ? "" : "La touche n'a pas pu être envoyée : " + outcome + ".";
        await Task.Delay(120).ConfigureAwait(true);
        await RefreshAsync().ConfigureAwait(true);
    }

    private async Task RefreshAsync()
    {
        if (_reading)
        {
            return;
        }
        _reading = true;
        try
        {
            TerminalView? view = await _commands.ReadScreenAsync(_tabId).ConfigureAwait(true);
            if (view is null)
            {
                _status.Text = "L'écran de cet onglet ne peut pas être lu : sa session ne tourne pas, ou ClaudeSessions n'est pas à jour.";
                return;
            }
            string text = string.Join('\n', view.Lines);
            if (text != _screen.Text)
            {
                bool atEnd = _scroller.VerticalOffset >= _scroller.ScrollableHeight - 8;
                _screen.Text = text;
                if (atEnd)
                {
                    _ = Dispatcher.BeginInvoke(_scroller.ScrollToEnd, DispatcherPriority.Background);
                }
            }
        }
        finally
        {
            _reading = false;
        }
    }
}
