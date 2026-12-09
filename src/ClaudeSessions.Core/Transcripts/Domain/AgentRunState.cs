namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>Where a subagent stands, as the transcripts tell it.</summary>
public enum AgentRunState
{
    /// <summary>It works, or was launched or messaged and has not ended since.</summary>
    Running,

    /// <summary>It completed and handed its result back.</summary>
    Done,

    /// <summary>It was killed or stopped, or has gone silent while its session no longer runs.</summary>
    Stopped,
}
