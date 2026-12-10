using System;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>The zoom of the Conversations window, by steps of a tenth between its bounds.</summary>
public static class ViewZoom
{
    /// <summary>How much one gesture changes the zoom.</summary>
    public const double Step = 0.1;

    /// <summary>Gives the zoom after a gesture.</summary>
    /// <param name="zoom">The current zoom.</param>
    /// <param name="gesture">The gesture.</param>
    /// <returns>The new zoom, within <see cref="ConversationLayout.MinZoom"/> and <see cref="ConversationLayout.MaxZoom"/>.</returns>
    public static double Next(double zoom, ZoomGesture gesture)
    {
        double next = gesture switch
        {
            ZoomGesture.In => zoom + Step,
            ZoomGesture.Out => zoom - Step,
            _ => ConversationLayout.Default.Zoom,
        };
        return Math.Round(Math.Clamp(next, ConversationLayout.MinZoom, ConversationLayout.MaxZoom), 2);
    }

    /// <summary>Gives the zoom during a pinch, in whole steps, so that the view is laid out again only when a step is crossed.</summary>
    /// <param name="start">The zoom when the two fingers came down.</param>
    /// <param name="scale">How far the fingers have spread since, 1 when they have not moved.</param>
    /// <returns>The new zoom, a whole number of steps within <see cref="ConversationLayout.MinZoom"/> and <see cref="ConversationLayout.MaxZoom"/>.</returns>
    public static double Pinched(double start, double scale)
    {
        double steps = Math.Round(start * scale / Step);
        return Math.Round(Math.Clamp(steps * Step, ConversationLayout.MinZoom, ConversationLayout.MaxZoom), 2);
    }
}
