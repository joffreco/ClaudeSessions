using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClaudeSessions.Adapters.ModelChat;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The free chat with the local model of joff-quizz, over the view as a subagent's conversation is: the messages drawn
/// as a session's, a field to write, and a button that clears the chat. It follows the chat by long polling while open.
/// </summary>
internal sealed class ModelPanel : IDisposable
{
    // How long one read may wait for the model's answer; the API grants up to a minute.
    private const int WaitSeconds = 50;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly Grid _host;
    private readonly IModelChat _chat;
    private readonly TaskCompletionSource _closed = new();
    private readonly CancellationTokenSource _open = new();
    private readonly StackPanel _entries = new() { MaxWidth = EntryView.ColumnWidth };
    private readonly ScrollViewer _scroller;
    private readonly TextBlock _status = new() { FontSize = Look.CaptionSize, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(Look.Space1, Look.Space1, 0, 0) };
    private readonly TextBox _field = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44, MaxHeight = 200, PlaceholderText = "Écrire au modèle", VerticalContentAlignment = VerticalAlignment.Center, FontSize = Look.BodySize };
    private readonly Button _send = new() { Content = "Envoyer", Margin = new Thickness(Look.Space2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Button _clear = new() { Content = "Effacer", VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _overlay = new();
    private ModelChatView _view = new([], false);
    private CancellationTokenSource? _read;
    private string? _problem;
    private bool _sending;

    private ModelPanel(Grid host, IModelChat chat)
    {
        _host = host;
        _chat = chat;
        _scroller = new ScrollViewer { Content = _entries, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    /// <summary>Shows the model chat until the user goes back.</summary>
    /// <param name="host">The grid the panel covers.</param>
    /// <param name="chat">The chat, read here or through the bridge.</param>
    /// <returns>The panel's controller, to close it from outside, and when it is closed.</returns>
    public static AgentPanelHandle Show(Grid host, IModelChat chat)
    {
        ModelPanel panel = new(host, chat);
        panel.Build();
        _ = panel.FollowAsync();
        return new AgentPanelHandle(panel.Close, panel._closed.Task);
    }

    private void Build()
    {
        Button back = new() { Content = "←", MinWidth = Look.IsDesktop ? 32 : Look.TouchSize, Margin = new Thickness(0, 0, 8, 0) };
        ToolTip.SetTip(back, Wording.BackToConversation);
        back.Click += (_, _) => Close();
        _clear.Click += async (_, _) => await ClearAsync().ConfigureAwait(true);
        DockPanel top = new() { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(back, Dock.Left);
        top.Children.Add(back);
        DockPanel.SetDock(_clear, Dock.Right);
        top.Children.Add(_clear);
        top.Children.Add(new TextBlock { Text = Wording.ModelChat, FontSize = Look.TitleSize, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });

        _send.Click += async (_, _) => await SendAsync().ConfigureAwait(true);
        _field.TextChanged += (_, _) => UpdateSend();
        _field.AddHandler(InputElement.KeyDownEvent, OnFieldKey, RoutingStrategies.Tunnel);
        Grid row = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(_field);
        Grid.SetColumn(_send, 1);
        row.Children.Add(_send);
        StackPanel bottom = new() { MaxWidth = EntryView.ColumnWidth, Margin = new Thickness(0, Look.Space2, 0, 0) };
        bottom.Children.Add(row);
        bottom.Children.Add(_status.Paint(TextBlock.ForegroundProperty, Palette.Secondary));

        DockPanel content = new();
        DockPanel.SetDock(top, Dock.Top);
        content.Children.Add(top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        content.Children.Add(bottom);
        content.Children.Add(_scroller);
        _overlay.Child = content;
        _overlay.Padding = new Thickness(Look.Space3);
        _overlay.Paint(Border.BackgroundProperty, Palette.Background);
        Grid.SetColumnSpan(_overlay, Math.Max(1, _host.ColumnDefinitions.Count));
        Grid.SetRowSpan(_overlay, Math.Max(1, _host.RowDefinitions.Count));
        _host.Children.Add(_overlay);
        Draw();
        UpdateSend();
    }

    /// <summary>Releases the panel's cancellation, once its reading has ended after it was closed.</summary>
    public void Dispose()
    {
        _open.Dispose();
    }

    private void Close()
    {
        if (_open.IsCancellationRequested)
        {
            return;
        }
        _open.Cancel();
        _host.Children.Remove(_overlay);
        _closed.TrySetResult();
    }

    // Reads the chat at once, then waits each time for the model's next answer; a failure is shown and retried.
    private async Task FollowAsync()
    {
        bool first = true;
        while (!_open.IsCancellationRequested)
        {
            using CancellationTokenSource read = CancellationTokenSource.CreateLinkedTokenSource(_open.Token);
            _read = read;
            try
            {
                string json = await _chat.ReadAsync(_view.Messages.Count, first ? 0 : WaitSeconds, read.Token).ConfigureAwait(true);
                first = false;
                _problem = null;
                Show(ModelChatView.Parse(json));
            }
            catch (OperationCanceledException)
            {
                // Closed, or restarted after a message or a clearing changed what to wait for.
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException)
            {
                _problem = Wording.ModelUnreachable;
                Draw();
                await Pause().ConfigureAwait(true);
            }
            finally
            {
                _read = null;
            }
        }
        Dispose();
    }

    private async Task Pause()
    {
        try
        {
            await Task.Delay(RetryDelay, _open.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
    }

    // A message or a clearing changes the count to wait for: the read under way starts again with it.
    private void Restart()
    {
        _read?.Cancel();
    }

    private void Show(ModelChatView view)
    {
        bool same = view.Busy == _view.Busy && view.Messages.SequenceEqual(_view.Messages);
        _view = view;
        if (!same)
        {
            Draw();
        }
    }

    private void Draw()
    {
        bool atEnd = _scroller.Offset.Y >= _scroller.Extent.Height - _scroller.Viewport.Height - 8;
        _entries.Children.Clear();
        if (_view.Messages.Count == 0)
        {
            _entries.Children.Add(new TextBlock { Text = Wording.ModelChatEmpty, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(Look.Space2) }.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        }
        foreach (ModelChatMessage message in _view.Messages)
        {
            ConversationEntry entry = message.FromOwner
                ? new UserPrompt(message.At, message.Text)
                : new AssistantMessage(message.At, [new AssistantText(message.Text)], EndsTurn: true);
            _entries.Children.Add(EntryView.Of(entry, final: !message.FromOwner));
        }
        _status.Text = _problem ?? (_view.Busy ? Wording.ModelThinking : "");
        _status.IsVisible = _status.Text.Length > 0;
        _clear.IsEnabled = _view.Messages.Count > 0 && !_view.Busy;
        if (atEnd)
        {
            Dispatcher.UIThread.Post(() => _scroller.ScrollToEnd(), DispatcherPriority.Background);
        }
    }

    private void UpdateSend()
    {
        _send.IsEnabled = !_sending && !string.IsNullOrWhiteSpace(_field.Text);
    }

    private void OnFieldKey(object? sender, KeyEventArgs e)
    {
        // As in the session's field: on a phone, the keyboard's Enter writes a new line and the button sends.
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !OperatingSystem.IsAndroid())
        {
            e.Handled = true;
            _ = SendAsync();
        }
    }

    private async Task SendAsync()
    {
        string text = _field.Text?.Trim() ?? "";
        if (_sending || text.Length == 0)
        {
            return;
        }
        _sending = true;
        UpdateSend();
        try
        {
            await _chat.SendAsync(text, _open.Token).ConfigureAwait(true);
            _field.Text = "";
            _problem = null;
            _view = _view with { Messages = [.. _view.Messages, new ModelChatMessage("user", text, DateTimeOffset.Now)], Busy = true };
            Draw();
            Dispatcher.UIThread.Post(() => _scroller.ScrollToEnd(), DispatcherPriority.Background);
            Restart();
        }
        catch (HttpRequestException exception)
        {
            _problem = exception.StatusCode == HttpStatusCode.Conflict ? Wording.ModelStillAnswering : Wording.ModelNotSent;
            Draw();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _sending = false;
            UpdateSend();
        }
    }

    private async Task ClearAsync()
    {
        if (!await ConfirmDialog.AskAsync(_host, "Effacer la conversation ?", Wording.ModelClearQuestion, "Effacer").ConfigureAwait(true))
        {
            return;
        }
        try
        {
            await _chat.ClearAsync(_open.Token).ConfigureAwait(true);
            _problem = null;
            _view = new ModelChatView([], false);
            Draw();
            Restart();
        }
        catch (HttpRequestException exception)
        {
            _problem = exception.StatusCode == HttpStatusCode.Conflict ? Wording.ModelStillAnswering : Wording.ModelUnreachable;
            Draw();
        }
        catch (OperationCanceledException)
        {
        }
    }
}
