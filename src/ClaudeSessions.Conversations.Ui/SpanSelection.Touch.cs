using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// A finger selects as on Android: a swipe only scrolls, a long press selects the word under it, two handles move
/// either end of the selection, across blocks and messages, the view scrolling when one goes past its edge, and a bar
/// above offers Copier and Tout sélectionner. A tap elsewhere ends it; there is never more than one. A text control
/// left alone selected a little of itself at each swipe that started on it, and kept it.
/// </summary>
internal sealed partial class SpanSelection
{
    // The drop of a handle, and the margin around it that the finger can take it by.
    private const double HandleSize = 22;
    private const double HandleReach = 12;
    private const double BarGap = 10;
    private const double Edge = 4;
    // How far a finger moves before a touch is no longer a tap.
    private const double TapSlop = 10;
    // Waited after the system's long press (about 400 ms) before the word is selected: at once, it came too soon.
    private static readonly System.TimeSpan HoldExtra = System.TimeSpan.FromMilliseconds(300);

    private static readonly AttachedProperty<bool> KeepsMenuProperty =
        AvaloniaProperty.RegisterAttached<SpanSelection, Control, bool>("KeepsMenu");

    private readonly Canvas _layer;

    /// <summary>
    /// Keeps the long press on a control's texts for its menu, whose actions a selection would hide, such as going back
    /// to before one of the user's messages.
    /// </summary>
    /// <param name="control">The control.</param>
    public static void KeepMenu(Control control)
    {
        control.SetValue(KeepsMenuProperty, true);
    }
    private Border? _startHandle;
    private Border? _endHandle;
    private Border? _bar;
    private bool _touchShown;
    private Point? _touchPressed;
    private Point _touchAt;
    private bool _touchHeld;
    private System.IDisposable? _pendingHold;
    private Border? _dragged;
    private Vector _grab;
    private double _lineMiddle;

    private void AttachTouch()
    {
        _scroller.AddHandler(InputElement.HoldingEvent, OnHolding, RoutingStrategies.Bubble);
        // On the way down, before the text, as for the press.
        _scroller.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (e.Pointer.Type == PointerType.Touch)
            {
                OnTouchMoved(e);
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        _scroller.ScrollChanged += (_, _) => PlaceTouch();
        _scroller.SizeChanged += (_, _) => PlaceTouch();
    }

    // A touch on a text is kept from the text, which would select with it: the swipe scrolls the view, whose
    // gesture recognizer still sees the press, and a long press selects a word (OnHolding).
    private void OnTouchPressed(PointerPressedEventArgs e)
    {
        _touchPressed = e.GetPosition(_scroller);
        _touchAt = _touchPressed.Value;
        _touchHeld = false;
        _pendingHold?.Dispose();
        if (e.Source is Visual source && !IsOnControl(source) && source.FindAncestorOfType<SelectableTextBlock>(includeSelf: true) is not null)
        {
            e.Handled = true;
        }
    }

    // The text holds the touch from its press and would select from its start to the finger at each move: the move is
    // kept from it too, the gesture recognizer of the view still seeing it.
    private void OnTouchMoved(PointerEventArgs e)
    {
        _touchAt = e.GetPosition(_scroller);
        if (e.Source is Visual source && !IsOnControl(source) && source.FindAncestorOfType<SelectableTextBlock>(includeSelf: true) is not null)
        {
            e.Handled = true;
        }
    }

    private void OnTouchReleased(PointerReleasedEventArgs e)
    {
        if (_touchShown && !_touchHeld && _touchPressed is Point pressed && Distance(e.GetPosition(_scroller), pressed) < TapSlop)
        {
            HideTouch();
        }
        _touchPressed = null;
    }

    // Handled, the long press opens no menu: the menu stays for a press beside the texts.
    private void OnHolding(object? sender, HoldingRoutedEventArgs e)
    {
        if (e.PointerType != PointerType.Touch || e.HoldingState != HoldingState.Started || _touchPressed is not Point at
            || e.Source is not Visual source || IsOnControl(source)
            || source.FindAncestorOfType<SelectableTextBlock>(includeSelf: true) is not SelectableTextBlock pressed
            || pressed.GetSelfAndVisualAncestors().Any(visual => visual.GetValue(KeepsMenuProperty))
            || _scroller.TranslatePoint(at, pressed) is not Point inside)
        {
            return;
        }
        (int start, int end) = SpanSelectionRules.Word(TextOf(pressed), IndexAt(pressed, inside));
        if (end == start)
        {
            return;
        }
        e.Handled = true;
        _touchHeld = true;
        _pendingHold?.Dispose();
        _pendingHold = Avalonia.Threading.DispatcherTimer.RunOnce(() => SelectHeldWord(pressed, start, end), HoldExtra);
    }

    // The finger still down where it pressed: the word is selected.
    private void SelectHeldWord(SelectableTextBlock pressed, int start, int end)
    {
        _pendingHold = null;
        if (_touchPressed is not Point at || Distance(_touchAt, at) >= TapSlop)
        {
            return;
        }
        HideTouch();
        _blocks = [.. _messages.GetLogicalDescendants().OfType<SelectableTextBlock>().Where(block => block.IsEffectivelyVisible)];
        int index = _blocks.IndexOf(pressed);
        if (index < 0)
        {
            return;
        }
        _parts = [new BlockSelection(index, start, end)];
        Show();
        ShowTouch();
    }

    private void ShowTouch()
    {
        _startHandle ??= Handle(start: true);
        _endHandle ??= Handle(start: false);
        _bar ??= Bar();
        if (!_touchShown)
        {
            _layer.Children.Add(_startHandle);
            _layer.Children.Add(_endHandle);
            _layer.Children.Add(_bar);
            _touchShown = true;
        }
        PlaceTouch();
    }

    private void HideTouch()
    {
        if (!_touchShown)
        {
            return;
        }
        _touchShown = false;
        _dragged = null;
        _layer.Children.Clear();
        Clear();
    }

    // The handles at the two ends, the bar above the start or, without room there, below the end; each hidden while
    // its end is out of sight, and the bar while a handle moves.
    private void PlaceTouch()
    {
        if (!_touchShown || _startHandle is null || _endHandle is null || _bar is null)
        {
            return;
        }
        if (_parts.Count == 0 || Caret(_parts[0].Block, _parts[0].Start, atEnd: false) is not Rect start
            || Caret(_parts[^1].Block, _parts[^1].End, atEnd: true) is not Rect end)
        {
            // The texts were drawn again, as for another tab.
            HideTouch();
            return;
        }
        Canvas.SetLeft(_startHandle, start.X - HandleReach - HandleSize);
        Canvas.SetTop(_startHandle, start.Bottom - HandleReach);
        _startHandle.IsVisible = InSight(start);
        Canvas.SetLeft(_endHandle, end.X - HandleReach);
        Canvas.SetTop(_endHandle, end.Bottom - HandleReach);
        _endHandle.IsVisible = InSight(end);
        _bar.Measure(Size.Infinity);
        Size bar = _bar.DesiredSize;
        double top = start.Top - BarGap - bar.Height;
        if (top < Edge)
        {
            top = end.Bottom + HandleSize + BarGap;
        }
        double left = (start.X + end.X - bar.Width) / 2;
        if (start.Top != end.Top)
        {
            left = (_layer.Bounds.Width - bar.Width) / 2;
        }
        Canvas.SetLeft(_bar, System.Math.Clamp(left, Edge, System.Math.Max(Edge, _layer.Bounds.Width - bar.Width - Edge)));
        Canvas.SetTop(_bar, top);
        _bar.IsVisible = _dragged is null && (InSight(start) || InSight(end)) && top + bar.Height <= _layer.Bounds.Height;
    }

    private bool InSight(Rect caret)
    {
        return caret.Bottom > 0 && caret.Top < _layer.Bounds.Height;
    }

    // Where a place of a text stands in the layer, as a caret: its left edge at the start of a selection, the right
    // edge of the character before it at the end, so that an end at a line's end stays on that line.
    private Rect? Caret(int blockIndex, int index, bool atEnd)
    {
        if (blockIndex >= _blocks.Count)
        {
            return null;
        }
        SelectableTextBlock block = _blocks[blockIndex];
        if (!block.IsAttachedToVisualTree())
        {
            return null;
        }
        Rect caret;
        if (atEnd && index > 0 && block.TextLayout.HitTestTextRange(index - 1, 1).LastOrDefault() is { Height: > 0 } before)
        {
            caret = new Rect(before.Right, before.Top, 0, before.Height);
        }
        else if (block.TextLayout.HitTestTextRange(index, 1).FirstOrDefault() is { Height: > 0 } after)
        {
            caret = new Rect(after.Left, after.Top, 0, after.Height);
        }
        else
        {
            caret = block.TextLayout.HitTestTextPosition(index);
        }
        if (block.TranslatePoint(new Point(block.Padding.Left + caret.X, block.Padding.Top + caret.Y), _layer) is not Point origin)
        {
            return null;
        }
        return new Rect(origin, new Size(0, caret.Height));
    }

    private Border Handle(bool start)
    {
        // A drop whose point touches the text: a quarter square joined to a circle, mirrored for the start.
        string data = start
            ? $"M{HandleSize},0 L{HandleSize / 2},0 A{HandleSize / 2},{HandleSize / 2} 0 1 0 {HandleSize},{HandleSize / 2} Z"
            : $"M0,0 L{HandleSize / 2},0 A{HandleSize / 2},{HandleSize / 2} 0 1 1 0,{HandleSize / 2} Z";
        Path drop = new() { Data = Geometry.Parse(data), Width = HandleSize, Height = HandleSize };
        drop.Paint(Shape.FillProperty, Palette.Accent);
        Border handle = new() { Padding = new Thickness(HandleReach), Background = Brushes.Transparent, Child = drop };
        handle.PointerPressed += (_, e) => StartHandleDrag(handle, start, e);
        handle.PointerMoved += (_, e) => MoveHandle(handle, e);
        handle.PointerReleased += (_, _) => EndHandleDrag();
        handle.PointerCaptureLost += (_, _) => EndHandleDrag();
        return handle;
    }

    // A handle moves its end of the selection as a mouse drag from the other end would, scrolling included.
    private void StartHandleDrag(Border handle, bool start, PointerPressedEventArgs e)
    {
        if (_parts.Count == 0)
        {
            return;
        }
        BlockSelection first = _parts[0];
        BlockSelection last = _parts[^1];
        Rect? moved = start ? Caret(first.Block, first.Start, atEnd: false) : Caret(last.Block, last.End, atEnd: true);
        if (moved is not Rect caret)
        {
            return;
        }
        e.Handled = true;
        e.Pointer.Capture(handle);
        _dragged = handle;
        _grab = new Point(caret.X, caret.Bottom) - e.GetPosition(_layer);
        _lineMiddle = caret.Height / 2;
        _anchor = start ? new TextPoint(last.Block, last.End) : new TextPoint(first.Block, first.Start);
        _dragging = true;
        PlaceTouch();
    }

    private void MoveHandle(Border handle, PointerEventArgs e)
    {
        if (!ReferenceEquals(_dragged, handle) || _anchor is not TextPoint anchor)
        {
            return;
        }
        Point tip = e.GetPosition(_layer) + _grab;
        if (_layer.TranslatePoint(new Point(tip.X, tip.Y - _lineMiddle), _scroller) is not Point at)
        {
            return;
        }
        _last = at;
        Select(anchor, at);
        if (IsPast(at))
        {
            _scrolling.Start();
        }
        else
        {
            _scrolling.Stop();
        }
    }

    private void EndHandleDrag()
    {
        if (_dragged is null)
        {
            return;
        }
        _dragged = null;
        StopDrag();
        PlaceTouch();
    }

    private Border Bar()
    {
        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        buttons.Children.Add(BarButton("Copier", CopyTouchAsync));
        buttons.Children.Add(BarButton("Tout sélectionner", () =>
        {
            SelectWholeMessages();
            return System.Threading.Tasks.Task.CompletedTask;
        }));
        Border bar = new()
        {
            Child = buttons,
            CornerRadius = new CornerRadius(Look.RadiusSmall + 4),
            Padding = new Thickness(Look.Space1),
            BoxShadow = BoxShadows.Parse("0 2 12 0 #40000000"),
        };
        return bar.Paint(Border.BackgroundProperty, Palette.Card);
    }

    private static Button BarButton(string label, System.Func<System.Threading.Tasks.Task> action)
    {
        Button button = new()
        {
            Content = label,
            MinHeight = 40,
            Padding = new Thickness(Look.Space2 + 4, Look.Space1),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add(Look.TextButton);
        button.Click += async (_, _) => await action().ConfigureAwait(true);
        return button;
    }

    private async System.Threading.Tasks.Task CopyTouchAsync()
    {
        string text = Text();
        HideTouch();
        await Copying.ToClipboardAsync(_scroller, text).ConfigureAwait(true);
    }

    // Every text of the messages the selection touches, as Android's « Tout sélectionner » takes the whole field.
    private void SelectWholeMessages()
    {
        if (_parts.Count == 0)
        {
            return;
        }
        int firstMessage = MessageOf(_blocks[_parts[0].Block]);
        int lastMessage = MessageOf(_blocks[_parts[^1].Block]);
        int[] inside = [.. Enumerable.Range(0, _blocks.Count).Where(index => MessageOf(_blocks[index]) is int message && message >= firstMessage && message <= lastMessage)];
        if (inside.Length == 0)
        {
            return;
        }
        Select(new TextPoint(inside[0], 0), new TextPoint(inside[^1], TextOf(_blocks[inside[^1]]).Length));
    }
}
