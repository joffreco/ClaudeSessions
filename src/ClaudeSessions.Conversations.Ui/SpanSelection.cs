using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Lets the mouse select freely across the conversation: a text control selects within itself only, and each
/// paragraph, item or code block is one. A drag that leaves the block it started in selects the blocks it crosses,
/// the view scrolling when the mouse goes past its top or bottom; Ctrl+C and « Copier la sélection » copy the whole.
/// The text selected is held once the button is released, so that Ctrl+C copies it wherever the focus is, and even
/// after the message was drawn again. A finger selects as on a phone, see SpanSelection.Touch.cs.
/// </summary>
internal sealed partial class SpanSelection
{
    // How far the mouse moves before a press becomes a drag, so that a click stays a click.
    private const double DragThreshold = 3;

    // The scrolling while the mouse is past the view: a step at each tick, larger the further it is.
    private static readonly TimeSpan ScrollTick = TimeSpan.FromMilliseconds(40);
    private const double ScrollFactor = 0.5;
    private const double MaxScrollStep = 60;

    private static readonly AttachedProperty<SpanSelection?> OwnerProperty =
        AvaloniaProperty.RegisterAttached<SpanSelection, Control, SpanSelection?>("Owner");

    private readonly ScrollViewer _scroller;
    private readonly Panel _messages;
    private readonly DispatcherTimer _scrolling;
    private List<SelectableTextBlock> _blocks = [];
    private IReadOnlyList<BlockSelection> _parts = [];
    private TextPoint? _anchor;
    private Point _pressed;
    private Point _last;
    private bool _pressing;
    private bool _dragging;
    private string _held = "";

    private SpanSelection(ScrollViewer scroller, Panel messages, Panel view)
    {
        _scroller = scroller;
        _messages = messages;
        _layer = new Canvas();
        view.Children.Add(_layer);
        AttachTouch();
        _scrolling = new DispatcherTimer { Interval = ScrollTick };
        _scrolling.Tick += (_, _) => ScrollWhilePast();
        scroller.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        scroller.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        scroller.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        scroller.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => StopDrag(), RoutingStrategies.Bubble, handledEventsToo: true);
        // A text clears its part when the focus leaves it, for the field or a menu: the selection is shown again.
        scroller.AddHandler(InputElement.LostFocusEvent, (_, _) => Dispatcher.UIThread.Post(ShowIfSpanning), RoutingStrategies.Bubble, handledEventsToo: true);
        scroller.SetValue(OwnerProperty, this);
    }

    /// <summary>Lets the mouse select across the messages of a view.</summary>
    /// <param name="scroller">The view that scrolls the messages.</param>
    /// <param name="messages">The messages, one child each.</param>
    /// <param name="view">The panel that holds the view, where the handles and the bar of a finger's selection go.</param>
    /// <returns>The selection, for <see cref="Of"/>.</returns>
    public static SpanSelection Attach(ScrollViewer scroller, Panel messages, Panel view)
    {
        return new SpanSelection(scroller, messages, view);
    }

    /// <summary>Gets the selection spanning several blocks that includes a text, if any.</summary>
    /// <param name="block">The text.</param>
    /// <returns>The selection, or null when the text is not part of one.</returns>
    public static SpanSelection? Of(SelectableTextBlock block)
    {
        foreach (Visual visual in block.GetVisualAncestors())
        {
            if (visual is Control control && control.GetValue(OwnerProperty) is SpanSelection owner)
            {
                return owner.Includes(block) ? owner : null;
            }
        }
        return null;
    }

    /// <summary>Gets whether the selection spans several blocks.</summary>
    public bool Spans => _parts.Select(part => part.Block).Distinct().Skip(1).Any();

    /// <summary>Gets the text selected, and shows the selection again in case a menu took the focus from it.</summary>
    /// <returns>The text, the blocks joined as <see cref="SpanSelectionRules.Text"/> says.</returns>
    public string Text()
    {
        Show();
        return SpanSelectionRules.Text(_parts, index => TextOf(_blocks[index]), index => MessageOf(_blocks[index]));
    }

    /// <summary>Gets whether a key press asks for a copy.</summary>
    /// <param name="e">The key press.</param>
    /// <returns>Whether it is Ctrl+C, Cmd+C or Ctrl+Insert.</returns>
    public static bool IsCopy(KeyEventArgs e)
    {
        return (e.Key == Key.C && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
            || (e.Key == Key.Insert && e.KeyModifiers == KeyModifiers.Control);
    }

    /// <summary>Gets the text a copy takes from the conversation.</summary>
    /// <param name="focused">The control that has the keyboard, if any.</param>
    /// <returns>The text, or null when nothing is selected here or when the control has a selection of its own.</returns>
    public string? ToCopy(object? focused)
    {
        if (focused is TextBox field && field.SelectionStart != field.SelectionEnd)
        {
            return null;
        }
        if (focused is SelectableTextBlock { SelectedText.Length: > 0 } block && !Includes(block))
        {
            return IsOutside(block) ? null : block.SelectedText;
        }
        string text = _touchShown ? Text() : _held;
        return text.Length > 0 ? text : null;
    }

    /// <summary>Forgets the text held when another text of the window, outside the conversation, takes the focus.</summary>
    /// <param name="focused">The control that takes it.</param>
    public void ForgetIfOutside(object? focused)
    {
        if (focused is SelectableTextBlock block && IsOutside(block))
        {
            Forget();
        }
    }

    /// <summary>Forgets the selection, for another conversation.</summary>
    public void Forget()
    {
        HideTouch();
        Clear();
        _blocks = [];
    }

    private bool IsOutside(SelectableTextBlock block)
    {
        return !_scroller.IsVisualAncestorOf(block);
    }

    private bool Includes(SelectableTextBlock block)
    {
        int index = _blocks.IndexOf(block);
        return Spans && _parts.Any(part => part.Block == index);
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(_scroller);
        if (e.Pointer.Type == PointerType.Touch)
        {
            OnTouchPressed(e);
            return;
        }
        if (e.Pointer.Type != PointerType.Mouse || !point.Properties.IsLeftButtonPressed)
        {
            return;
        }
        HideTouch();
        if (IsOnControl(e.Source))
        {
            // A press on a button or a scroll bar stays theirs: capturing it would take their release, and their click.
            return;
        }
        Clear();
        _blocks = [.. _messages.GetLogicalDescendants().OfType<SelectableTextBlock>().Where(block => block.IsEffectivelyVisible)];
        _pressing = true;
        if (e.ClickCount > 1 || _blocks.Count == 0)
        {
            return;
        }
        _pressed = point.Position;
        _last = point.Position;
        _anchor = PointAt(point.Position);
        if (e.Source is not Visual source || source.FindAncestorOfType<SelectableTextBlock>(includeSelf: true) is null)
        {
            // A press beside the texts: the drag is the view's, which no text captures.
            e.Pointer.Capture(_scroller);
        }
    }

    private static bool IsOnControl(object? source)
    {
        return source is Visual visual
            && (visual.FindAncestorOfType<Button>(includeSelf: true) is not null
                || visual.FindAncestorOfType<ScrollBar>(includeSelf: true) is not null
                || visual.FindAncestorOfType<TextBox>(includeSelf: true) is not null);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Touch)
        {
            return;
        }
        if (_anchor is not TextPoint anchor || !e.GetCurrentPoint(_scroller).Properties.IsLeftButtonPressed)
        {
            return;
        }
        _last = e.GetPosition(_scroller);
        if (!_dragging && Distance(_last, _pressed) < DragThreshold)
        {
            return;
        }
        _dragging = true;
        Select(anchor, _last);
        if (IsPast(_last))
        {
            _scrolling.Start();
        }
        else
        {
            _scrolling.Stop();
        }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Touch)
        {
            OnTouchReleased(e);
            return;
        }
        if (_dragging && _anchor is TextPoint anchor)
        {
            Select(anchor, e.GetPosition(_scroller));
            if (_parts.Count > 0 && !_parts.Any(part => _blocks[part.Block].IsFocused))
            {
                // The focus on a text of the selection, when the press was beside the texts, so that the field lets go
                // of a selection of its own; moved from a text of the selection, it would clear that text's part.
                _blocks[_parts.Any(part => part.Block == anchor.Block) ? anchor.Block : _parts[0].Block].Focus();
            }
        }
        StopDrag();
        if (ReferenceEquals(e.Pointer.Captured, _scroller))
        {
            e.Pointer.Capture(null);
        }
    }

    // The end of a press, by its release or because the text under it was drawn again: what it selected is held, the
    // word or the line of a double or triple click, which a text selects by itself, included.
    private void StopDrag()
    {
        if (_pressing)
        {
            _held = _dragging ? Text() : _blocks.Select(block => block.SelectedText).FirstOrDefault(text => !string.IsNullOrEmpty(text)) ?? "";
        }
        _pressing = false;
        _dragging = false;
        _anchor = null;
        _scrolling.Stop();
    }

    // The view scrolls while the mouse is past it, and the selection follows the text that comes under the mouse.
    private void ScrollWhilePast()
    {
        if (!_dragging || _anchor is not TextPoint anchor || !IsPast(_last))
        {
            _scrolling.Stop();
            return;
        }
        double past = _last.Y < 0 ? _last.Y : _last.Y - _scroller.Bounds.Height;
        double step = Math.Clamp(past * ScrollFactor, -MaxScrollStep, MaxScrollStep);
        _scroller.Offset = new Vector(_scroller.Offset.X, Math.Clamp(_scroller.Offset.Y + step, 0, _scroller.ScrollBarMaximum.Y));
        _scroller.UpdateLayout();
        Select(anchor, _last);
    }

    private bool IsPast(Point point)
    {
        return point.Y < 0 || point.Y > _scroller.Bounds.Height;
    }

    private void Select(TextPoint anchor, Point at)
    {
        if (PointAt(at) is TextPoint focus)
        {
            Select(anchor, focus);
        }
    }

    private void Select(TextPoint anchor, TextPoint focus)
    {
        IReadOnlyList<BlockSelection> parts = SpanSelectionRules.Ranges(anchor, focus, index => TextOf(_blocks[index]).Length);
        if (parts.Count == 0 && _touchShown)
        {
            // A handle on the other one: the selection keeps its last character rather than vanishing.
            return;
        }
        foreach (BlockSelection gone in _parts.Where(old => !parts.Any(part => part.Block == old.Block)))
        {
            _blocks[gone.Block].ClearSelection();
        }
        _parts = parts;
        Show();
        PlaceTouch();
    }

    private void ShowIfSpanning()
    {
        if (Spans && !_dragging)
        {
            Show();
        }
    }

    private void Show()
    {
        foreach (BlockSelection part in _parts)
        {
            SelectableTextBlock block = _blocks[part.Block];
            if (block.SelectionStart != part.Start || block.SelectionEnd != part.End)
            {
                block.SelectionStart = part.Start;
                block.SelectionEnd = part.End;
            }
        }
    }

    private void Clear()
    {
        foreach (BlockSelection part in _parts.Where(part => part.Block < _blocks.Count))
        {
            _blocks[part.Block].ClearSelection();
        }
        _held = "";
        _parts = [];
    }

    // The place under a point of the view: in the text under it, else at the end of the text above it or at the
    // start of the one below, a text beside the point on the same line being taken first.
    private TextPoint? PointAt(Point point)
    {
        int above = -1;
        for (int index = 0; index < _blocks.Count; index++)
        {
            SelectableTextBlock block = _blocks[index];
            if (block.TranslatePoint(default, _scroller) is not Point origin)
            {
                continue;
            }
            Rect bounds = new(origin, block.Bounds.Size);
            if (point.Y < bounds.Top)
            {
                return above >= 0 ? new TextPoint(above, TextOf(_blocks[above]).Length) : new TextPoint(index, 0);
            }
            if (point.Y <= bounds.Bottom && (point.X <= bounds.Right || !SameLineAfter(index, bounds)))
            {
                return new TextPoint(index, IndexAt(block, point - origin));
            }
            above = index;
        }
        return above >= 0 ? new TextPoint(above, TextOf(_blocks[above]).Length) : null;
    }

    // Whether the next text stands to the right on the same line, as the cells of a table do.
    private bool SameLineAfter(int index, Rect bounds)
    {
        return index + 1 < _blocks.Count
            && _blocks[index + 1].TranslatePoint(default, _scroller) is Point next
            && next.Y < bounds.Bottom && next.X >= bounds.Right;
    }

    private static int IndexAt(SelectableTextBlock block, Point point)
    {
        Point inside = new(point.X - block.Padding.Left, point.Y - block.Padding.Top);
        TextHitTestResult hit = block.TextLayout.HitTestPoint(inside);
        return Math.Clamp(hit.TextPosition, 0, TextOf(block).Length);
    }

    private static string TextOf(SelectableTextBlock block)
    {
        return block.Inlines is { Count: > 0 } inlines ? inlines.Text ?? "" : block.Text ?? "";
    }

    private int MessageOf(SelectableTextBlock block)
    {
        Control? message = block;
        while (message is not null && !ReferenceEquals(message.Parent, _messages))
        {
            message = message.Parent as Control;
        }
        return message is null ? -1 : _messages.Children.IndexOf(message);
    }

    private static double Distance(Point one, Point other)
    {
        Vector delta = one - other;
        return Math.Sqrt((delta.X * delta.X) + (delta.Y * delta.Y));
    }
}
