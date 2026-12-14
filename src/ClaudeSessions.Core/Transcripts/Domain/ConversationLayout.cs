using System;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>How the user left the Conversations window: its zoom, the width of its tab list, and whether its menu offers the local model.</summary>
/// <param name="Zoom">The scale of the whole window, 1 at its natural size.</param>
/// <param name="ListWidth">The width of the tab list beside the conversation, in device-independent pixels.</param>
/// <param name="LocalModel">True when the menu offers to open the local model's tabs; off until the user turns it on.</param>
public sealed record ConversationLayout(double Zoom, double ListWidth, bool LocalModel = false)
{
    /// <summary>The smallest zoom.</summary>
    public const double MinZoom = 0.5;

    /// <summary>The largest zoom.</summary>
    public const double MaxZoom = 3.0;

    /// <summary>The narrowest tab list.</summary>
    public const double MinListWidth = 200;

    /// <summary>The widest tab list.</summary>
    public const double MaxListWidth = 600;

    /// <summary>Gets the preferences of a window never adjusted.</summary>
    public static ConversationLayout Default { get; } = new(1.0, 320);

    /// <summary>Brings each value within its bounds; a value that is not a number takes its default.</summary>
    /// <returns>The preferences, usable as they are.</returns>
    public ConversationLayout Normalized()
    {
        return new ConversationLayout(
            double.IsFinite(Zoom) ? Math.Round(Math.Clamp(Zoom, MinZoom, MaxZoom), 2) : Default.Zoom,
            double.IsFinite(ListWidth) ? Math.Clamp(ListWidth, MinListWidth, MaxListWidth) : Default.ListWidth,
            LocalModel);
    }
}
