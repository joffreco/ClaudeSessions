namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>A moment in a subagent's life, as the main transcript and its meta file tell it.</summary>
public enum AgentSignalKind
{
    /// <summary>The call that started it.</summary>
    Launched,

    /// <summary>A message sent to it, which starts it again.</summary>
    Messaged,

    /// <summary>It completed: a completed notice, its report handed back, a foreground call's result, or its meta's finished flag.</summary>
    Completed,

    /// <summary>A notice that it was killed.</summary>
    Killed,

    /// <summary>A notice, written when a session resumes, that it did not finish before the previous session ended.</summary>
    Resumed,

    /// <summary>Its meta says the user stopped it.</summary>
    StoppedByUser,
}
