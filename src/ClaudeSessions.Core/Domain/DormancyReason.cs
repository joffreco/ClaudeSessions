namespace ClaudeSessions.Core.Domain;

/// <summary>Why a tab has no session process.</summary>
public enum DormancyReason
{
    /// <summary>The tab was not shown since the app started.</summary>
    NotStarted,

    /// <summary>The user put the tab to sleep.</summary>
    Manual,

    /// <summary>Nobody used the tab for the chosen delay.</summary>
    Idle,

    /// <summary>The session ran an older Claude Code than the installed one.</summary>
    Outdated,
}
