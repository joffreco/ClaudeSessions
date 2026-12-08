namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>What an update asked from Conversations replaces on the PC.</summary>
public enum UpdateTarget
{
    /// <summary>Every app: ClaudeSessions quits for the installer and comes back with its sessions.</summary>
    ClaudeSessions,

    /// <summary>Conversations alone: ClaudeSessions and its sessions keep running.</summary>
    Conversations,
}
