using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// A gauge of the status line drawn as the WPF app and ClaudeSessions draw it: a disc whose filled slice, from twelve
/// o'clock clockwise, is the percentage, over a faint track; its words are in the tooltip.
/// </summary>
internal static class StatusPie
{
    private const double GaugeSize = 11;
    private const double LabeledGaugeSize = 16;

    /// <summary>Draws a gauge.</summary>
    /// <param name="gauge">The gauge.</param>
    /// <param name="brush">Its color.</param>
    /// <returns>The disc.</returns>
    public static Control Of(StatusGauge gauge, IBrush brush)
    {
        double size = gauge.Labeled ? LabeledGaugeSize : GaugeSize;
        double radius = size / 2;
        Grid pie = new() { Width = size, Height = size, Margin = new Thickness(1, 0, 1, 0), Background = Brushes.Transparent };
        ToolTip.SetTip(pie, gauge.Text);
        pie.Children.Add(new Ellipse { Fill = brush, Opacity = 0.25 });
        pie.Children.Add(new Ellipse { Stroke = brush, StrokeThickness = 1 });
        if (gauge.Percent >= 100)
        {
            pie.Children.Add(new Ellipse { Fill = brush });
            return pie;
        }
        if (gauge.Percent <= 0)
        {
            return pie;
        }
        double angle = gauge.Percent / 100.0 * 2 * Math.PI;
        Point center = new(radius, radius);
        Point end = new(radius + (radius * Math.Sin(angle)), radius - (radius * Math.Cos(angle)));
        StreamGeometry slice = new();
        using (StreamGeometryContext context = slice.Open())
        {
            context.BeginFigure(center, isFilled: true);
            context.LineTo(new Point(radius, 0));
            context.ArcTo(end, new Size(radius, radius), 0, gauge.Percent > 50, SweepDirection.Clockwise);
            context.EndFigure(isClosed: true);
        }
        pie.Children.Add(new Path { Data = slice, Fill = brush });
        return pie;
    }
}
