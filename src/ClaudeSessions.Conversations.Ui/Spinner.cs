using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The working mark of the WPF app and of ClaudeSessions: three quarters of a ring that turns once a second, drawn in
/// the secondary text colour. It turns in eight steps, all spinners on one timer: a smooth animation redrew the
/// whole window at the display's rate (120 times a second on a Pixel 8) for as long as Claude worked, which kept a
/// processor core busy and drained the phone's battery; eight steps redraw it eight times a second.
/// </summary>
internal sealed class Spinner : Arc
{
    private const double Step = 45;
    private static readonly TimeSpan StepPeriod = TimeSpan.FromSeconds(1.0 / 8);
    private static readonly HashSet<Spinner> Attached = [];
    private static readonly DispatcherTimer Timer = CreateTimer();

    private static bool _paused;

    private readonly RotateTransform _rotation = new();

    /// <summary>
    /// Gets or sets whether every spinner stands still, while the app is out of sight: a phone whose screen is off
    /// went on redrawing the window eight times a second, at a tenth of a core.
    /// </summary>
    public static bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            if (value)
            {
                Timer.Stop();
            }
            else if (Attached.Count > 0)
            {
                Timer.Start();
            }
        }
    }

    /// <summary>Creates a spinner.</summary>
    /// <param name="size">Its width and height.</param>
    public Spinner(double size)
    {
        Width = size;
        Height = size;
        StartAngle = 0;
        SweepAngle = 270;
        StrokeThickness = System.Math.Max(1.5, size / 7);
        StrokeLineCap = PenLineCap.Round;
        VerticalAlignment = VerticalAlignment.Center;
        RenderTransform = _rotation;
        this.Paint(StrokeProperty, Palette.Secondary);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Attached.Add(this);
        if (!_paused)
        {
            Timer.Start();
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Attached.Remove(this);
        if (Attached.Count == 0)
        {
            Timer.Stop();
        }
    }

    // A hidden spinner is left still, so that a window where none shows is not redrawn at all.
    private static DispatcherTimer CreateTimer()
    {
        DispatcherTimer timer = new() { Interval = StepPeriod };
        timer.Tick += (_, _) =>
        {
            foreach (Spinner spinner in Attached)
            {
                if (spinner.IsEffectivelyVisible)
                {
                    spinner._rotation.Angle = (spinner._rotation.Angle + Step) % 360;
                }
            }
        };
        return timer;
    }
}
