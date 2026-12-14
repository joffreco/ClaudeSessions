namespace ClaudeSessions.Core.Domain;

/// <summary>What runs in a tab.</summary>
public enum TabKind
{
    /// <summary>Claude Code.</summary>
    Claude,

    /// <summary>A chat with the local model (ollama-connector, ollama-local repo).</summary>
    Ministral,
}
