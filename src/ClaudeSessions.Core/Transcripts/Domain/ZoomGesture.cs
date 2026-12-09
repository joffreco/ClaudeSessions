namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>What the user asks of the zoom: Ctrl and plus or the wheel up, Ctrl and minus or the wheel down, Ctrl and 0.</summary>
public enum ZoomGesture
{
    /// <summary>One step larger.</summary>
    In,

    /// <summary>One step smaller.</summary>
    Out,

    /// <summary>Back to the natural size.</summary>
    Reset,
}
