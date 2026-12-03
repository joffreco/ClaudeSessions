namespace ClaudeSessions.Core.Domain;

/// <summary>The state mark Claude Code puts in front of a tab's title, as ClaudeSessions shows it.</summary>
public enum TabMark
{
    /// <summary>No mark: the session does not run, or has not set its title yet.</summary>
    None,

    /// <summary>The green ✳: the session runs and waits for the user.</summary>
    Idle,

    /// <summary>A spinner: the session works.</summary>
    Working,
}
