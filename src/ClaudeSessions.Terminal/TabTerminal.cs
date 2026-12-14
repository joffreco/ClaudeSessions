using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Transcripts.Domain;
using Microsoft.Terminal.Wpf;

namespace ClaudeSessions.Terminal;

/// <summary>
/// The terminal of one tab: a Windows Terminal control connected to the session process. Each
/// launch gets a fresh control and a fresh process; events are raised on the UI thread. A stopped
/// terminal has neither, and shows its background or the placeholder it is given until it is launched
/// again. Whether a tab should run is decided elsewhere; the terminal only runs what it is told. The
/// app that hosts it says whether the dark mode is in force and paints its background, which shows
/// before the control loads.
/// </summary>
public sealed class TabTerminal : Border
{
    private const string BracketedPasteStart = "\u001b[200~";
    private const string BracketedPasteEnd = "\u001b[201~";
    private const string RedrawKey = "\u000c";
    private static readonly TimeSpan SubmitQuiet = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan SubmitMaxWait = TimeSpan.FromSeconds(2);
    // How long after the output settles, once Enter is pressed, the field is read to check that the message left.
    private static readonly TimeSpan SubmitCheckDelay = TimeSpan.FromMilliseconds(400);
    // Between the two Escapes that empty the field.
    private static readonly TimeSpan ClearFieldPause = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MenuTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan MenuKeyPause = TimeSpan.FromMilliseconds(60);
    // Long enough apart that two Escapes never read as the double Escape that opens the rewind menu.
    private static readonly TimeSpan EscapePause = TimeSpan.FromMilliseconds(1200);
    private const string UpKey = "\u001b[A";
    private const string EscapeKey = "\u001b";
    private const char BackspaceKey = '\u007f';

    private readonly string _fontFamily;
    private readonly Func<bool> _isDark;
    private readonly ISessionScreenReader _reader;
    private readonly bool _readsField;
    private short _fontSize;
    private TerminalControl? _control;
    private TerminalControl? _connectedControl;
    private ConPtyConnection? _connection;
    private bool _redrawPending;
    // Stopwatch timestamp of the last output, written on the connection's thread.
    private long _lastOutput;
    // What the session writes while a rewind drives its menu; null otherwise. Written on the connection's thread.
    private readonly Lock _tapLock = new();
    private StringBuilder? _tap;
    // The last output of the session, to read a dialog drawn before the app was asked to answer it.
    private readonly StringBuilder _recent = new();
    // The screen of the session, rebuilt from its output to read its field. Written on the connection's thread.
    private TerminalScreen _screen = new(120, 30);
    private const int RecentKept = 64 * 1024;
    private bool _rewinding;

    /// <summary>Creates an empty terminal; nothing runs until <see cref="Launch"/>.</summary>
    /// <param name="fontFamily">Font of the terminal.</param>
    /// <param name="fontSize">Font size, in points.</param>
    /// <param name="isDark">Tells whether the dark mode is in force, read at each launch and each repaint.</param>
    /// <param name="background">Background shown around and before the control; a brush the app repaints follows the mode.</param>
    /// <param name="reader">Reads the screen of the program the tab runs.</param>
    /// <param name="readsField">True when the reader finds the program's field on the screen, so that a message is
    /// refused while none shows; false for a program whose screen is not read.</param>
    public TabTerminal(string fontFamily, short fontSize, Func<bool> isDark, Brush background, ISessionScreenReader reader, bool readsField)
    {
        _fontFamily = fontFamily;
        _fontSize = fontSize;
        _isDark = isDark;
        _reader = reader;
        _readsField = readsField;
        Background = background;
        IsVisibleChanged += (_, _) => RedrawIfPending();
    }

    /// <summary>Raised when the session sets a new title.</summary>
    public event Action<string>? TitleChanged;

    /// <summary>Raised when the process ends on its own, with its exit code.</summary>
    public event Action<int>? Exited;

    /// <summary>Raised each time the terminal writes to the session, with what it wrote: keys, pastes, reports.</summary>
    public event Action<string>? InputWritten;

    /// <summary>True once a process was launched and until it ends or is killed.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Starts the session process in a fresh terminal, ending any previous one.</summary>
    /// <param name="commandLine">Full command line of the process.</param>
    public void Launch(string commandLine)
    {
        Kill();
        OscTitleParser titles = new();
        ConPtyConnection connection = new(commandLine);
        TerminalScreen screen = new(120, 30);
        lock (_tapLock)
        {
            _screen = screen;
        }
        connection.Resized += (columns, rows) =>
        {
            lock (_tapLock)
            {
                screen.Resize(columns, rows);
            }
        };
        bool titled = false;
        connection.OutputObserved += data =>
        {
            Interlocked.Exchange(ref _lastOutput, Stopwatch.GetTimestamp());
            lock (_tapLock)
            {
                _tap?.Append(data);
                screen.Feed(data);
                _recent.Append(data);
                if (_recent.Length > 2 * RecentKept)
                {
                    _recent.Remove(0, _recent.Length - RecentKept);
                }
            }
            if (OnOutputObserved(titles, data) && !titled)
            {
                titled = true;
                FocusOnceReady(connection);
            }
        };
        connection.Exited += code => Dispatcher.BeginInvoke(() => OnExited(connection, code));
        connection.StartFailed += reason => Dispatcher.BeginInvoke(() => OnExited(connection, -1));
        connection.InputWritten += data => InputWritten?.Invoke(data);
        TerminalControl control = new() { Focusable = true };
        control.Loaded += (_, _) => Connect(control, connection);
        _connection = connection;
        _control = control;
        Child = control;
        IsRunning = true;
    }

    /// <summary>
    /// Ends the process without raising <see cref="Exited"/> and destroys the terminal control, so that
    /// both free their memory; the terminal shows its background until the next <see cref="Launch"/>.
    /// </summary>
    public void Stop()
    {
        Kill();
        DestroyControl();
        Child = null;
    }

    /// <summary>Shows something in place of a stopped terminal, until the next <see cref="Launch"/>.</summary>
    /// <param name="placeholder">What the tab shows.</param>
    public void ShowPlaceholder(UIElement placeholder)
    {
        if (!IsRunning)
        {
            Child = placeholder;
        }
    }

    /// <summary>Ends the process without raising <see cref="Exited"/>.</summary>
    public void Kill()
    {
        _connection?.Dispose();
        _connection = null;
        IsRunning = false;
    }

    /// <summary>Changes the font size, at once when the terminal runs, else at its next launch.</summary>
    /// <param name="fontSize">The size, in points.</param>
    public void SetFontSize(short fontSize)
    {
        _fontSize = fontSize;
        if (_control is TerminalControl control && ReferenceEquals(control, _connectedControl) && _connection is not null)
        {
            ApplyFont(control, _connection);
        }
    }

    /// <summary>Repaints the running terminal in the theme of the mode in force; a later launch takes it anyway.</summary>
    public void Repaint()
    {
        SetFontSize(_fontSize);
    }

    /// <summary>Gives the keyboard focus to the terminal.</summary>
    public void FocusTerminal()
    {
        _control?.Focus();
    }

    /// <summary>Copies the selected text to the clipboard.</summary>
    public void CopySelection()
    {
        string selected = _control?.GetSelectedText() ?? "";
        if (selected.Length > 0)
        {
            Clipboard.SetText(selected);
        }
    }

    /// <summary>Pastes the clipboard text into the session, as a bracketed paste.</summary>
    public void PasteClipboard()
    {
        if (_connection is not null && Clipboard.ContainsText())
        {
            _connection.WriteInput(BracketedPasteStart + Clipboard.GetText() + BracketedPasteEnd);
        }
    }

    /// <summary>
    /// Types a message into the session and submits it with Enter. A message on several lines goes as a
    /// bracketed paste, so that its line breaks stay in the message instead of submitting each line; Enter
    /// follows once the session has stopped drawing, since Claude Code loses an Enter that comes while it turns
    /// the path of a pasted image into an attachment. A slash command or a ! command on one line is typed key by
    /// key, as Claude Code only recognises them typed, and submitted at once. Nothing is typed into a field that
    /// already holds text, which the message would join, nor while no field shows, as when a question of the program
    /// waits and Enter would answer it with the message; and the field must be empty once Enter is pressed, else
    /// Enter is pressed once more, then the message is said not submitted.
    /// </summary>
    /// <param name="text">The message.</param>
    /// <param name="trace">Told each step, for the journal of the messages sent; the last step gives what the terminal showed.</param>
    /// <returns>Sent, NotRunning, FieldNotEmpty, NoField or NotSubmitted.</returns>
    public async Task<PromptOutcome> SubmitPromptAsync(string text, Action<string>? trace = null)
    {
        if (!IsRunning || _connection is not ConPtyConnection connection)
        {
            return PromptOutcome.NotRunning;
        }
        string? before = PromptField();
        if (before is null && _readsField)
        {
            // The screen may be caught in the middle of a redraw: read it again once the session stops drawing.
            trace?.Invoke("no field on screen; waiting for the screen to settle");
            await WaitForQuietAsync(SubmitMaxWait).ConfigureAwait(true);
            if (!ReferenceEquals(_connection, connection) || !IsRunning)
            {
                return PromptOutcome.NotRunning;
            }
            before = PromptField();
            if (before is null)
            {
                trace?.Invoke("refused: still no field on screen: " + ScreenEnd());
                return PromptOutcome.NoField;
            }
        }
        if (before is { Length: > 0 })
        {
            trace?.Invoke("refused: the field already holds " + Quote(before));
            return PromptOutcome.FieldNotEmpty;
        }
        string message = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        bool typed = !message.Contains('\n', StringComparison.Ordinal) && (message.StartsWith('/') || message.StartsWith('!'));
        long start = Stopwatch.GetTimestamp();
        if (typed)
        {
            connection.WriteInput(message + "\r");
            trace?.Invoke("typed key by key, with Enter");
        }
        else
        {
            connection.WriteInput(BracketedPasteStart + message + BracketedPasteEnd);
            trace?.Invoke("pasted");
            bool settled = await WaitForQuietAsync(SubmitMaxWait).ConfigureAwait(true);
            if (!ReferenceEquals(_connection, connection) || !IsRunning)
            {
                trace?.Invoke("Enter not sent: the session ended or was started again meanwhile");
                return PromptOutcome.NotRunning;
            }
            connection.WriteInput("\r");
            trace?.Invoke($"Enter sent after {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms{(settled ? "" : ", the output never settled")}");
        }
        for (int attempt = 0; ; attempt++)
        {
            await WaitForQuietAsync(SubmitMaxWait).ConfigureAwait(true);
            await Task.Delay(SubmitCheckDelay).ConfigureAwait(true);
            if (!ReferenceEquals(_connection, connection) || !IsRunning)
            {
                return PromptOutcome.NotRunning;
            }
            string? after = PromptField();
            if (after is not { Length: > 0 })
            {
                trace?.Invoke("submitted; screen after: " + ScreenEnd());
                return PromptOutcome.Sent;
            }
            if (attempt == 1)
            {
                trace?.Invoke("not submitted, the field still holds " + Quote(after) + "; screen after: " + ScreenEnd());
                return PromptOutcome.NotSubmitted;
            }
            trace?.Invoke("the field still holds " + Quote(after) + ": Enter once more");
            connection.WriteInput("\r");
        }
    }

    /// <summary>What the terminal shows, as text.</summary>
    /// <returns>The rows, without the blank ones at the bottom; null when no session runs.</returns>
    public TerminalView? Screen()
    {
        if (!IsRunning)
        {
            return null;
        }
        lock (_tapLock)
        {
            List<string> lines = [];
            for (int row = 0; row < _screen.Rows; row++)
            {
                lines.Add(_screen.Line(row));
            }
            while (lines.Count > 0 && lines[^1].Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }
            return new TerminalView(lines, _screen.Columns);
        }
    }

    /// <summary>What the field of the program holds, read on the screen.</summary>
    /// <returns>The text typed; empty when nothing is; null when no field shows or the screen is not read.</returns>
    public string? PromptField()
    {
        lock (_tapLock)
        {
            return _reader.PromptField(_screen);
        }
    }

    /// <summary>The prompt the program suggests, faint, in its empty field.</summary>
    /// <returns>The suggestion; null when the field holds text or shows none.</returns>
    public string? PromptSuggestion()
    {
        lock (_tapLock)
        {
            return _reader.PromptSuggestion(_screen);
        }
    }

    // The last rows of the screen that hold something, for the journal.
    private string ScreenEnd()
    {
        lock (_tapLock)
        {
            List<string> rows = [];
            for (int row = _screen.Rows - 1; row >= 0 && rows.Count < 8; row--)
            {
                string line = _screen.Line(row).Trim();
                if (line.Length > 0)
                {
                    rows.Insert(0, line.Length > 120 ? line[..120] : line);
                }
            }
            return string.Join(" | ", rows);
        }
    }

    private static string Quote(string text)
    {
        string flat = text.ReplaceLineEndings(" ");
        return "\"" + (flat.Length > 80 ? flat[..80] + "…" : flat) + "\"";
    }

    // Waits until the output has been quiet for a moment, at least that long and at most the given time (a session
    // at work never stops drawing its spinner).
    // Returns false when the time ran out first.
    private async Task<bool> WaitForQuietAsync(TimeSpan max)
    {
        long start = Stopwatch.GetTimestamp();
        await Task.Delay(SubmitQuiet).ConfigureAwait(true);
        while (Stopwatch.GetElapsedTime(Interlocked.Read(ref _lastOutput)) < SubmitQuiet)
        {
            if (Stopwatch.GetElapsedTime(start) >= max)
            {
                return false;
            }
            await Task.Delay(50).ConfigureAwait(true);
        }
        return true;
    }

    /// <summary>
    /// Takes the session back to before one of the user's messages through the program's rewind menu (<c>/rewind</c>
    /// for Claude Code), reading the screen at each step: the menu must open, point at the chosen message once moved
    /// up, and offer the restore wanted; otherwise it is closed and nothing is restored. The program then puts the
    /// message back in its field, which is emptied, so that the next message sent goes alone.
    /// </summary>
    /// <param name="prompt">The text of the message to go back to.</param>
    /// <param name="steps">How far up the menu's list the message sits, the last one being 1.</param>
    /// <param name="mode">What to restore.</param>
    /// <returns>What became of the rewind; NotSupported when the program has no rewind menu.</returns>
    public async Task<RewindOutcome> RewindAsync(string prompt, int steps, RewindMode mode)
    {
        if (_reader.RewindMenu is not IRewindMenuReader menu)
        {
            return RewindOutcome.NotSupported;
        }
        if (!IsRunning || _connection is not ConPtyConnection connection)
        {
            return RewindOutcome.NotRunning;
        }
        if (_rewinding)
        {
            return RewindOutcome.MenuNotFound;
        }
        _rewinding = true;
        lock (_tapLock)
        {
            _tap = new StringBuilder();
        }
        try
        {
            connection.WriteInput(menu.OpenCommand);
            if (!await WaitForScreenAsync(menu.ListShown).ConfigureAwait(true))
            {
                await CloseMenuAsync(connection, 1).ConfigureAwait(true);
                return RewindOutcome.MenuNotFound;
            }
            await WaitForQuietAsync(SubmitMaxWait).ConfigureAwait(true);
            for (int step = 0; step < steps; step++)
            {
                connection.WriteInput(UpKey);
                await Task.Delay(MenuKeyPause).ConfigureAwait(true);
            }
            lock (_tapLock)
            {
                _tap.Clear();
            }
            connection.WriteInput("\r");
            if (!await WaitForScreenAsync(menu.ChoicesShown).ConfigureAwait(true))
            {
                await CloseMenuAsync(connection, 2).ConfigureAwait(true);
                return RewindOutcome.MenuNotFound;
            }
            await WaitForQuietAsync(SubmitMaxWait).ConfigureAwait(true);
            string output = TapText();
            if (!menu.PointsAt(output, prompt))
            {
                await CloseMenuAsync(connection, 2).ConfigureAwait(true);
                return RewindOutcome.MessageMismatch;
            }
            if (menu.ChoiceKey(output, mode) is not char key)
            {
                await CloseMenuAsync(connection, 2).ConfigureAwait(true);
                return RewindOutcome.OptionUnavailable;
            }
            connection.WriteInput(key.ToString());
            await WaitForQuietAsync(MenuTimeout).ConfigureAwait(true);
            if (mode != RewindMode.Code && ReferenceEquals(_connection, connection))
            {
                // The field holds the message again, or its image marks: more Backspaces than characters empty it.
                connection.WriteInput(new string(BackspaceKey, prompt.Length + 64));
            }
            return RewindOutcome.Done;
        }
        finally
        {
            lock (_tapLock)
            {
                _tap = null;
            }
            _rewinding = false;
        }
    }

    /// <summary>
    /// Approves the plan the session shows, choosing « Yes » in its dialog with the keys, after reading the dialog in
    /// the last output: the hook of Claude Code may refuse a plan, not approve it.
    /// </summary>
    /// <param name="autoMode">True for « Yes, and use auto mode », false for « Yes, manually approve edits ».</param>
    /// <returns>Done, or Expired when no plan dialog shows in the last output.</returns>
    public AnswerOutcome ApprovePlan(bool autoMode)
    {
        if (!IsRunning || _connection is not ConPtyConnection connection)
        {
            return AnswerOutcome.Expired;
        }
        string recent;
        lock (_tapLock)
        {
            recent = _recent.ToString();
        }
        if (_reader.PlanApprovalKey(recent, autoMode) is not char key)
        {
            return AnswerOutcome.Expired;
        }
        connection.WriteInput(key.ToString());
        return AnswerOutcome.Done;
    }

    private string TapText()
    {
        lock (_tapLock)
        {
            return _tap?.ToString() ?? "";
        }
    }

    private async Task<bool> WaitForScreenAsync(Func<string, bool> shown)
    {
        long start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start) < MenuTimeout)
        {
            if (shown(TapText()))
            {
                return true;
            }
            await Task.Delay(50).ConfigureAwait(true);
        }
        return false;
    }

    private async Task CloseMenuAsync(ConPtyConnection connection, int escapes)
    {
        for (int press = 0; press < escapes && ReferenceEquals(_connection, connection); press++)
        {
            connection.WriteInput(EscapeKey);
            await Task.Delay(EscapePause).ConfigureAwait(true);
        }
    }

    /// <summary>Presses a key in the session, as if the user pressed it in the terminal.</summary>
    /// <param name="key">The key.</param>
    /// <returns>True when a session runs and received it.</returns>
    public bool SendKey(SessionKey key)
    {
        return key switch
        {
            SessionKey.Escape => TypeText(EscapeKey),
            SessionKey.ClearField => ClearField(),
            SessionKey.Up => TypeText(UpKey),
            SessionKey.Down => TypeText("\u001b[B"),
            SessionKey.Right => TypeText("\u001b[C"),
            SessionKey.Left => TypeText("\u001b[D"),
            SessionKey.Enter => TypeText("\r"),
            SessionKey.Tab => TypeText("\t"),
            SessionKey.ShiftTab => TypeText("\u001b[Z"),
            SessionKey.Backspace => TypeText("\u007f"),
            SessionKey.Interrupt => TypeText("\u0003"),
            _ => false,
        };
    }

    // Empties the field by Escape twice, checking between both that it still holds text.
    private bool ClearField()
    {
        if (!IsRunning || _connection is null)
        {
            return false;
        }
        if (PromptField() is { Length: > 0 })
        {
            _ = ClearFieldAsync();
        }
        return true;
    }

    private async Task ClearFieldAsync()
    {
        TypeText(EscapeKey);
        await Task.Delay(ClearFieldPause).ConfigureAwait(true);
        if (PromptField() is { Length: > 0 })
        {
            TypeText(EscapeKey);
        }
    }

    /// <summary>Sends typed text to the session.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True when a session runs and received it.</returns>
    public bool TypeText(string text)
    {
        if (!IsRunning || _connection is null)
        {
            return false;
        }
        _connection.WriteInput(text);
        return true;
    }

    /// <summary>
    /// Asks the session to repaint its whole screen (Ctrl+L), at once when the terminal is shown, else
    /// when it next is. Needed after a remote desktop reconnection, which leaves the control black.
    /// </summary>
    public void RequestRedraw()
    {
        _redrawPending = true;
        RedrawIfPending();
    }

    private void DestroyControl()
    {
        if (_control is not TerminalControl control)
        {
            return;
        }
        Child = null;
        DisposeHosts(control);
        _control = null;
        _connectedControl = null;
    }

    private static void DisposeHosts(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is HwndHost host)
            {
                host.Dispose();
                continue;
            }
            DisposeHosts(child);
        }
    }

    private void RedrawIfPending()
    {
        if (!_redrawPending || !IsVisible)
        {
            return;
        }
        _redrawPending = false;
        if (IsRunning && _connection is not null && _control is not null && ReferenceEquals(_control, _connectedControl))
        {
            _connection.WriteInput(RedrawKey);
        }
    }

    private void Connect(TerminalControl control, ConPtyConnection connection)
    {
        if (!ReferenceEquals(_connection, connection))
        {
            return;
        }
        HideScrollBar(control);
        ApplyFont(control, connection);
        control.Connection = connection;
        _connectedControl = control;
        FocusOnceReady(connection);
    }

    /// <summary>
    /// Gives the keyboard to a new terminal once its native window exists: at Loaded it may not yet, and
    /// a focus given then reaches WPF but not the terminal. Asked again at the first title, when Claude
    /// Code shows its prompt. Only the shown terminal of the active window takes it, so the focus is never
    /// taken from another tab or window.
    /// </summary>
    /// <param name="connection">Connection of the launch the focus belongs to; a later launch cancels it.</param>
    private void FocusOnceReady(ConPtyConnection connection)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (ReferenceEquals(_connection, connection) && _control is TerminalControl control && control.IsVisible && Window.GetWindow(control)?.IsActive == true)
            {
                control.Focus();
            }
        });
    }

    private void ApplyFont(TerminalControl control, ConPtyConnection connection)
    {
        bool dark = _isDark();
        control.SetTheme(TerminalThemes.For(dark), _fontFamily, _fontSize, ColorOf(TerminalThemes.BackgroundOf(dark)));
        if (control.Rows > 0 && control.Columns > 0)
        {
            connection.Resize((uint)control.Rows, (uint)control.Columns);
        }
    }

    private static void HideScrollBar(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollBar scrollBar)
            {
                scrollBar.Visibility = Visibility.Collapsed;
                ShrinkGridColumn(scrollBar);
                return;
            }
            HideScrollBar(child);
        }
    }

    private static void ShrinkGridColumn(ScrollBar scrollBar)
    {
        if (scrollBar.Parent is Grid grid && Grid.GetColumn(scrollBar) < grid.ColumnDefinitions.Count)
        {
            grid.ColumnDefinitions[Grid.GetColumn(scrollBar)].Width = GridLength.Auto;
        }
    }

    private bool OnOutputObserved(OscTitleParser titles, string data)
    {
        string? title = titles.Feed(data);
        if (title is null)
        {
            return false;
        }
        Dispatcher.BeginInvoke(() => TitleChanged?.Invoke(title));
        return true;
    }

    private void OnExited(ConPtyConnection connection, int exitCode)
    {
        if (!ReferenceEquals(_connection, connection))
        {
            return;
        }
        IsRunning = false;
        Exited?.Invoke(exitCode);
    }

    private static Color ColorOf(uint rgb)
    {
        return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}
