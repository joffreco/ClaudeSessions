using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The waiting mark of the WPF app: the ✳ that Windows draws as an eight-spoked asterisk in a rounded square, in the
/// success colour. Drawn as shapes so that every system shows it alike, whatever its emoji font.
/// </summary>
internal sealed class IdleMark : Border
{
    private const int Spokes = 4;
    private const double SpokeShare = 0.3;
    private const double Frame = 1.2;

    /// <summary>Creates the mark.</summary>
    /// <param name="size">Its width and height.</param>
    public IdleMark(double size)
    {
        Width = size;
        Height = size;
        BorderThickness = new Thickness(Frame);
        CornerRadius = new CornerRadius(size / 5);
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        this.Paint(BorderBrushProperty, Palette.Success);
        double inside = size - (2 * Frame);
        Path asterisk = new()
        {
            Data = Asterisk(inside / 2, size * SpokeShare),
            Width = inside,
            Height = inside,
            StrokeThickness = 1.3,
            StrokeLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Child = asterisk.Paint(Shape.StrokeProperty, Palette.Success);
    }

    /// <summary>Draws the spokes: four strokes through the centre, a quarter turn apart in eighths.</summary>
    /// <param name="center">The centre's distance from the top left corner of the frame's inside.</param>
    /// <param name="reach">How far each spoke runs from the centre.</param>
    /// <returns>The geometry of the asterisk.</returns>
    private static StreamGeometry Asterisk(double center, double reach)
    {
        StreamGeometry geometry = new();
        using StreamGeometryContext context = geometry.Open();
        for (int spoke = 0; spoke < Spokes; spoke++)
        {
            double angle = spoke * Math.PI / Spokes;
            Vector offset = new(reach * Math.Sin(angle), -reach * Math.Cos(angle));
            Point middle = new(center, center);
            context.BeginFigure(middle - offset, isFilled: false);
            context.LineTo(middle + offset);
            context.EndFigure(isClosed: false);
        }
        return geometry;
    }
}
