namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// The reader of a program whose screen the app does not read: it finds no field, no suggestion, no dialog and no
/// menu, so that what is sent is typed without the checks a known field allows.
/// </summary>
public sealed class PlainScreenReader : ISessionScreenReader
{
    /// <summary>The one reader, which keeps no state.</summary>
    public static readonly PlainScreenReader Instance = new();

    private PlainScreenReader()
    {
    }

    /// <inheritdoc />
    public IRewindMenuReader? RewindMenu => null;

    /// <inheritdoc />
    public string? PromptField(TerminalScreen screen)
    {
        return null;
    }

    /// <inheritdoc />
    public string? PromptSuggestion(TerminalScreen screen)
    {
        return null;
    }

    /// <inheritdoc />
    public char? PlanApprovalKey(string output, bool autoMode)
    {
        return null;
    }
}
