using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>The zoom of the Conversations window, by tenths between its bounds.</summary>
// category N/A §13.2 (error) and §13.4 (malicious): arithmetic on the zoom the window holds, which has no failure path and crosses no trust boundary.
public sealed class ViewZoomTests
{
    /// <summary>Ctrl and plus or minus, or the wheel, move the zoom by a tenth.</summary>
    [Theory]
    [InlineData(1.0, ZoomGesture.In, 1.1)]
    [InlineData(1.0, ZoomGesture.Out, 0.9)]
    [InlineData(1.3, ZoomGesture.Out, 1.2)]
    public void A_gesture_moves_the_zoom_by_a_step(double zoom, ZoomGesture gesture, double expected)
    {
        double next = ViewZoom.Next(zoom, gesture);

        Assert.Equal(expected, next);
    }

    /// <summary>Ctrl and 0 bring the window back to its natural size, from any zoom.</summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(2.4)]
    public void Reset_goes_back_to_the_natural_size(double zoom)
    {
        double next = ViewZoom.Next(zoom, ZoomGesture.Reset);

        Assert.Equal(1.0, next);
    }

    /// <summary>The zoom stops at its bounds instead of passing them.</summary>
    [Theory]
    [InlineData(3.0, ZoomGesture.In, 3.0)]
    [InlineData(0.5, ZoomGesture.Out, 0.5)]
    [InlineData(2.95, ZoomGesture.In, 3.0)]
    [InlineData(5.0, ZoomGesture.Out, 3.0)]
    public void The_zoom_stays_within_its_bounds(double zoom, ZoomGesture gesture, double expected)
    {
        double next = ViewZoom.Next(zoom, gesture);

        Assert.Equal(expected, next);
    }

    /// <summary>Fingers spreading or pinching scale the zoom they started from, to the nearest tenth.</summary>
    [Theory]
    [InlineData(1.0, 1.5, 1.5)]
    [InlineData(1.2, 0.5, 0.6)]
    [InlineData(1.0, 1.06, 1.1)]
    public void A_pinch_scales_the_zoom_it_started_from(double start, double scale, double expected)
    {
        double zoom = ViewZoom.Pinched(start, scale);

        Assert.Equal(expected, zoom);
    }

    /// <summary>A pinch that moves less than half a step leaves the zoom where it was, so the view is not laid out again.</summary>
    [Theory]
    [InlineData(1.0, 1.04)]
    [InlineData(1.0, 1.0)]
    public void A_small_pinch_keeps_the_zoom(double start, double scale)
    {
        double zoom = ViewZoom.Pinched(start, scale);

        Assert.Equal(start, zoom);
    }

    /// <summary>A pinch past either bound stops at it.</summary>
    [Theory]
    [InlineData(1.0, 10.0, 3.0)]
    [InlineData(1.0, 0.1, 0.5)]
    public void A_pinch_stays_within_the_bounds(double start, double scale, double expected)
    {
        double zoom = ViewZoom.Pinched(start, scale);

        Assert.Equal(expected, zoom);
    }
}
