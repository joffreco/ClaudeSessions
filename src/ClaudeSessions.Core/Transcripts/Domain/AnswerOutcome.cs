namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>What became of an answer to a dialog of Claude Code, sent from Conversations.</summary>
public enum AnswerOutcome
{
    /// <summary>The answer reached the session.</summary>
    Done,

    /// <summary>The dialog is no longer waiting: answered in the terminal, cancelled, or replaced by another.</summary>
    Expired,

    /// <summary>No open window of ClaudeSessions has this tab.</summary>
    NoSuchTab,

    /// <summary>ClaudeSessions is not running, or did not answer.</summary>
    Unreachable,
}
