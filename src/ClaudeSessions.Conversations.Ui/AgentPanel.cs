using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Shows a subagent's conversation over the view, read-only, as the main one is drawn, under a header that names the
/// agent and returns to the main conversation. It follows the agent while it is open.
/// </summary>
internal static class AgentPanel
{
    /// <summary>Most of an agent's last entries drawn; a long agent's start is left out.</summary>
    public const int MaxEntries = 200;

    private static readonly TimeSpan Period = TimeSpan.FromSeconds(1);

    /// <summary>Shows an agent's conversation until the user goes back.</summary>
    /// <param name="host">The grid the panel covers.</param>
    /// <param name="header">What names the agent: the tab, its kind, what it does.</param>
    /// <param name="read">Reads the agent's conversation.</param>
    /// <returns>The panel's controller, to close it from outside, and when it is closed.</returns>
    public static AgentPanelHandle Show(Grid host, string header, Func<Task<Conversation?>> read)
    {
        TaskCompletionSource closed = new();
        StackPanel entries = new() { MaxWidth = EntryView.ColumnWidth };
        ScrollViewer scroller = new() { Content = entries, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        TextBlock status = new() { FontSize = Look.CaptionSize, TextWrapping = TextWrapping.Wrap };
        status.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
        DispatcherTimer timer = new() { Interval = Period };
        Border overlay = new();
        bool reading = false;
        int drawnCount = -1;
        DateTimeOffset? drawnLast = null;

        async Task RefreshAsync()
        {
            if (reading)
            {
                return;
            }
            reading = true;
            try
            {
                Conversation? conversation = await read().ConfigureAwait(true);
                if (conversation is null)
                {
                    status.Text = Wording.AgentUnreadable;
                    return;
                }
                status.Text = "";
                ConversationEntry[] shown = [.. conversation.Entries.TakeLast(MaxEntries)];
                ConversationEntry? last = shown.Length > 0 ? shown[^1] : null;
                if (shown.Length == drawnCount && last?.Timestamp == drawnLast && last is not AssistantMessage)
                {
                    return;
                }
                bool atEnd = drawnCount < 0 || scroller.Offset.Y >= scroller.Extent.Height - scroller.Viewport.Height - 8;
                drawnCount = shown.Length;
                drawnLast = last?.Timestamp;
                entries.Children.Clear();
                for (int index = 0; index < shown.Length; index++)
                {
                    entries.Children.Add(EntryView.Of(shown[index], final: index == shown.Length - 1 && shown[index] is AssistantMessage));
                }
                if (atEnd)
                {
                    Dispatcher.UIThread.Post(() => scroller.ScrollToEnd(), DispatcherPriority.Background);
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

        void Close()
        {
            timer.Stop();
            host.Children.Remove(overlay);
            closed.TrySetResult();
        }

        Button back = new() { Content = "←", MinWidth = Look.IsDesktop ? 32 : Look.TouchSize, Margin = new Thickness(0, 0, 8, 0) };
        ToolTip.SetTip(back, Wording.BackToConversation);
        back.Click += (_, _) => Close();
        DockPanel top = new() { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(back, Dock.Left);
        top.Children.Add(back);
        top.Children.Add(new TextBlock { Text = header, FontSize = Look.TitleSize, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        DockPanel content = new();
        DockPanel.SetDock(top, Dock.Top);
        content.Children.Add(top);
        DockPanel.SetDock(status, Dock.Bottom);
        content.Children.Add(status);
        content.Children.Add(scroller);
        overlay.Child = content;
        overlay.Padding = new Thickness(Look.Space3);
        overlay.Paint(Border.BackgroundProperty, Palette.Background);
        Grid.SetColumnSpan(overlay, Math.Max(1, host.ColumnDefinitions.Count));
        Grid.SetRowSpan(overlay, Math.Max(1, host.RowDefinitions.Count));
        host.Children.Add(overlay);
        timer.Tick += async (_, _) => await RefreshAsync().ConfigureAwait(true);
        timer.Start();
        _ = RefreshAsync();
        return new AgentPanelHandle(Close, closed.Task);
    }
}
