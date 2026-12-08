using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The screen of a tab's terminal, drawn over the view and read again every moment, with the keys a menu of Claude
/// Code needs: <c>/usage</c>, <c>/model</c>, <c>/config</c> or <c>/resume</c> are answered from here, on a phone as
/// on a computer. The screen is made to fit a narrow view at a readable size (<see cref="TerminalText"/>), its long
/// rows wrapped, and follows its bottom, where the menus and the field are.
/// </summary>
internal static class TerminalPanel
{
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(700);

    /// <summary>Shows the panel until it is closed.</summary>
    /// <param name="host">The grid the panel is drawn over, whole.</param>
    /// <param name="title">The tab's title.</param>
    /// <param name="read">Reads the screen.</param>
    /// <param name="press">Presses a key.</param>
    /// <param name="type">Types characters, without Enter.</param>
    /// <returns>When the panel is closed.</returns>
    public static Task ShowAsync(Grid host, string title, Func<Task<TerminalView?>> read, Func<SessionKey, Task<PromptOutcome>> press, Func<string, Task<PromptOutcome>> type)
    {
        TaskCompletionSource closed = new();
        SelectableTextBlock screen = new() { FontFamily = Palette.CodeFont, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        screen.Paint(TextBlock.ForegroundProperty, Palette.Text);
        ScrollViewer scroller = new()
        {
            Content = screen,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        TextBlock status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        status.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
        DispatcherTimer timer = new() { Interval = Period };
        Border overlay = new();
        bool reading = false;
        bool first = true;

        async Task RefreshAsync()
        {
            if (reading)
            {
                return;
            }
            reading = true;
            try
            {
                TerminalView? view = await read().ConfigureAwait(true);
                if (view is null)
                {
                    status.Text = "L'écran de cet onglet ne peut pas être lu : sa session ne tourne pas, ou ClaudeSessions n'est pas à jour.";
                    return;
                }
                string text = string.Join('\n', TerminalText.Compact(view));
                if (text != screen.Text)
                {
                    bool atEnd = first || scroller.Offset.Y >= scroller.Extent.Height - scroller.Viewport.Height - 8;
                    first = false;
                    screen.Text = text;
                    if (atEnd)
                    {
                        Dispatcher.UIThread.Post(() => scroller.ScrollToEnd(), DispatcherPriority.Background);
                    }
                }
            }
            catch (System.IO.IOException exception)
            {
                status.Text = exception.Message;
            }
            finally
            {
                reading = false;
            }
        }

        async Task SendAsync(Func<Task<PromptOutcome>> action)
        {
            try
            {
                PromptOutcome outcome = await action().ConfigureAwait(true);
                status.Text = outcome == PromptOutcome.Sent ? "" : Wording.Sent(outcome);
            }
            catch (System.IO.IOException exception)
            {
                status.Text = exception.Message;
            }
            await Task.Delay(150).ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
        }

        void Close()
        {
            timer.Stop();
            host.Children.Remove(overlay);
            closed.TrySetResult();
        }

        WrapPanel keys = new() { Margin = new Thickness(0, 8, 0, 0) };
        foreach ((string label, SessionKey key) in new[]
        {
            ("↑", SessionKey.Up), ("↓", SessionKey.Down), ("←", SessionKey.Left), ("→", SessionKey.Right),
            ("Entrée", SessionKey.Enter), ("Échap", SessionKey.Escape), ("Tab", SessionKey.Tab), ("⇧Tab", SessionKey.ShiftTab), ("⌫", SessionKey.Backspace),
        })
        {
            Button button = new() { Content = label, MinWidth = 48, Margin = new Thickness(0, 0, 6, 6) };
            button.Click += async (_, _) => await SendAsync(() => press(key)).ConfigureAwait(true);
            keys.Children.Add(button);
        }
        TextBox typed = new() { PlaceholderText = "Caractères à taper, sans Entrée", Margin = new Thickness(0, 0, 8, 0) };
        Button typeButton = new() { Content = "Taper" };
        typeButton.Click += async (_, _) =>
        {
            string text = typed.Text ?? "";
            if (text.Length > 0)
            {
                typed.Text = "";
                await SendAsync(() => type(text)).ConfigureAwait(true);
            }
        };
        Grid typing = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 2, 0, 0) };
        typing.Children.Add(typed);
        Grid.SetColumn(typeButton, 1);
        typing.Children.Add(typeButton);

        Button close = new() { Content = "Fermer" };
        close.Click += (_, _) => Close();
        Grid header = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(new TextBlock { Text = "Terminal · " + title, FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        StackPanel bottom = new();
        bottom.Children.Add(keys);
        bottom.Children.Add(typing);
        bottom.Children.Add(status);
        DockPanel content = new();
        DockPanel.SetDock(header, Dock.Top);
        content.Children.Add(header);
        DockPanel.SetDock(bottom, Dock.Bottom);
        content.Children.Add(bottom);
        content.Children.Add(new Border { Child = scroller, Padding = new Thickness(8), CornerRadius = new CornerRadius(6) }.Paint(Border.BackgroundProperty, Palette.Background));
        overlay.Child = content;
        overlay.Padding = new Thickness(12);
        overlay.Paint(Border.BackgroundProperty, Palette.Card);
        Grid.SetColumnSpan(overlay, Math.Max(1, host.ColumnDefinitions.Count));
        Grid.SetRowSpan(overlay, Math.Max(1, host.RowDefinitions.Count));
        host.Children.Add(overlay);
        timer.Tick += async (_, _) => await RefreshAsync().ConfigureAwait(true);
        timer.Start();
        _ = RefreshAsync();
        return closed.Task;
    }
}
