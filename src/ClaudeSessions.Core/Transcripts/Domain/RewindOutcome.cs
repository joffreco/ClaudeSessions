namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>What became of a rewind asked from Conversations.</summary>
public enum RewindOutcome
{
    /// <summary>The session went back to before the chosen message.</summary>
    Done,

    /// <summary>ClaudeSessions is not running, or did not answer.</summary>
    Unreachable,

    /// <summary>No open window of ClaudeSessions has this tab.</summary>
    NoSuchTab,

    /// <summary>The tab's session is not running: asleep, ended, or never shown since the start.</summary>
    NotRunning,

    /// <summary>Claude Code shows a dialog whose answer the hook waits for, which the keys of the rewind would answer; nothing was typed.</summary>
    AwaitingApproval,

    /// <summary>The <c>/rewind</c> menu did not show up, or not as expected; it was closed.</summary>
    MenuNotFound,

    /// <summary>The menu pointed at another message than the chosen one; nothing was restored.</summary>
    MessageMismatch,

    /// <summary>The menu does not offer this restore for the chosen message, such as a code restore when no file changed.</summary>
    OptionUnavailable,

    /// <summary>The program the tab runs cannot go back to an earlier message; nothing was typed.</summary>
    NotSupported,
}
