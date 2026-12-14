namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>What became of a message sent from Conversations to a tab's session.</summary>
public enum PromptOutcome
{
    /// <summary>The message was typed into the session and submitted.</summary>
    Sent,

    /// <summary>The command was typed into the session and opens a menu of Claude Code, which ClaudeSessions shows in front.</summary>
    SentToMenu,

    /// <summary>ClaudeSessions is not running, or did not answer.</summary>
    Unreachable,

    /// <summary>No open window of ClaudeSessions has this tab.</summary>
    NoSuchTab,

    /// <summary>The tab's session is not running: asleep, ended, or never shown since the start.</summary>
    NotRunning,

    /// <summary>Claude Code shows a dialog whose answer the hook waits for; Enter would answer it, so nothing was sent.</summary>
    AwaitingApproval,

    /// <summary>The field of Claude Code already holds text, which the message would have joined; nothing was typed.</summary>
    FieldNotEmpty,

    /// <summary>The message was typed, but the field still held it after Enter was pressed twice: it was not submitted.</summary>
    NotSubmitted,

    /// <summary>Claude works, and what was asked would have interrupted it; nothing was done.</summary>
    Busy,

    /// <summary>
    /// The field of Claude Code shows nowhere on the screen, as while a question or a menu waits, which Enter would
    /// answer with the message; nothing was typed.
    /// </summary>
    NoField,
}
