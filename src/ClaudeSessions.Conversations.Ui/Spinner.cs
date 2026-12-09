using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The working mark of the WPF app and of ClaudeSessions: three quarters of a ring that turns once a second, drawn in
/// the secondary text colour.
/// </summary>
internal sealed class Spinner : Arc
{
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
        RenderTransform = new RotateTransform();
        Classes.Add(Look.Spin);
        this.Paint(StrokeProperty, Palette.Secondary);
    }
}
