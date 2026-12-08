namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>What a rewind of a session restores, as the <c>/rewind</c> menu of Claude Code offers it.</summary>
public enum RewindMode
{
    /// <summary>The conversation goes back to before the chosen message; the files stay as they are.</summary>
    Conversation,

    /// <summary>The files go back to how they were at the chosen message; the conversation stays.</summary>
    Code,

    /// <summary>Both the conversation and the files go back.</summary>
    CodeAndConversation,
}
