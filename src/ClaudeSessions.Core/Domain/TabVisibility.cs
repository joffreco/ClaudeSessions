namespace ClaudeSessions.Core.Domain;

/// <summary>How much of a tab the user can see right now.</summary>
public enum TabVisibility
{
    /// <summary>Another tab of its window is selected.</summary>
    Hidden,

    /// <summary>The selected tab of a window that is not the active one.</summary>
    Selected,

    /// <summary>The selected tab of the active window.</summary>
    OnScreen,
}
