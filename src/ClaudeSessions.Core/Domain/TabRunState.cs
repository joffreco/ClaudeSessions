namespace ClaudeSessions.Core.Domain;

/// <summary>Whether the session process of a tab exists.</summary>
public enum TabRunState
{
    /// <summary>No process: the tab was never shown since the app started, or it was put to sleep. It starts again when shown.</summary>
    Dormant,

    /// <summary>The session process runs.</summary>
    Running,

    /// <summary>The session process ended with an error; the tab shows a banner until it is resumed, renewed or closed.</summary>
    Failed,
}
