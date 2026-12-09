using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Holds a line of code wider than the screen and slides it sideways under a finger, with a fling, on a phone.
/// The scroll viewer of a code block nested in the vertical one of the conversation did not follow a sideways swipe
/// there, and could show its content already scrolled; this panel starts at the left and only moves when the finger
/// goes more sideways than up or down, leaving vertical swipes to the conversation.
/// </summary>
internal sealed class CodePan : Panel
{
    private const double Threshold = 8;
    private const double Friction = 0.95;
    private const double StopSpeed = 0.05;

    private readonly DispatcherTimer _fling = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private Point? _pressed;
    private bool _panning;
    private double _offset;
    private double _startOffset;
    private double _lastX;
    private long _lastTime;
    private double _speed;

    /// <summary>Creates the panel around its content.</summary>
    /// <param name="content">The content, measured at its full width.</param>
    public CodePan(Control content)
    {
        Children.Add(content);
        ClipToBounds = true;
        Background = Avalonia.Media.Brushes.Transparent;
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        PointerCaptureLost += (_, _) => Stop();
        _fling.Tick += (_, _) => Glide();
    }

    private double Overflow => Math.Max(0, Children[0].DesiredSize.Width - Bounds.Width);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        Control content = Children[0];
        content.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        return new Size(Math.Min(content.DesiredSize.Width, availableSize.Width), content.DesiredSize.Height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        Control content = Children[0];
        _offset = Math.Clamp(_offset, 0, Math.Max(0, content.DesiredSize.Width - finalSize.Width));
        content.Arrange(new Rect(-_offset, 0, Math.Max(content.DesiredSize.Width, finalSize.Width), finalSize.Height));
        return finalSize;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        _fling.Stop();
        if (e.Pointer.Type == PointerType.Mouse || Overflow <= 0)
        {
            return;
        }
        _pressed = e.GetPosition(this);
        _startOffset = _offset;
        _lastX = _pressed.Value.X;
        _lastTime = Environment.TickCount64;
        _speed = 0;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not Point pressed)
        {
            return;
        }
        Point at = e.GetPosition(this);
        double across = at.X - pressed.X;
        if (!_panning)
        {
            double down = Math.Abs(at.Y - pressed.Y);
            if (down > Threshold && down >= Math.Abs(across))
            {
                // Up or down: the conversation scrolls, this block lets go.
                _pressed = null;
                return;
            }
            if (Math.Abs(across) <= Threshold)
            {
                return;
            }
            _panning = true;
            e.Pointer.Capture(this);
        }
        long now = Environment.TickCount64;
        if (now > _lastTime)
        {
            _speed = (_lastX - at.X) / (now - _lastTime);
        }
        _lastX = at.X;
        _lastTime = now;
        MoveTo(_startOffset - across);
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        // A finger that stopped before lifting does not throw the line.
        bool fling = _panning && Math.Abs(_speed) > StopSpeed && Environment.TickCount64 - _lastTime < 100;
        if (_panning)
        {
            e.Handled = true;
            e.Pointer.Capture(null);
        }
        Stop();
        if (fling)
        {
            _fling.Start();
        }
    }

    private void Stop()
    {
        _pressed = null;
        _panning = false;
    }

    private void Glide()
    {
        _speed *= Friction;
        double before = _offset;
        MoveTo(_offset + (_speed * _fling.Interval.TotalMilliseconds));
        if (Math.Abs(_speed) < StopSpeed || before == _offset)
        {
            _fling.Stop();
        }
    }

    private void MoveTo(double offset)
    {
        double clamped = Math.Clamp(offset, 0, Overflow);
        if (clamped != _offset)
        {
            _offset = clamped;
            InvalidateArrange();
        }
    }
}
