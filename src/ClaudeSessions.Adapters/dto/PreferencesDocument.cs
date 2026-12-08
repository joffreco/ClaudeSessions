namespace ClaudeSessions.Adapters.Dto;

/// <summary>Serialized view preferences.</summary>
public sealed record PreferencesDocument
{
    /// <summary>Zoomed font size, in points, or null when not zoomed.</summary>
    public short? FontSize { get; init; }

    /// <summary>Lines scrolled per wheel notch, or null to follow Windows.</summary>
    public int? WheelLines { get; init; }

    /// <summary>Hours of inactivity before a tab is put to sleep, or null when tabs never sleep.</summary>
    public int? SuspendAfterHours { get; init; }

    /// <summary>False when outdated tabs are kept awake; null (the default) when they are put to sleep.</summary>
    public bool? SleepOutdatedTabs { get; init; }
}
