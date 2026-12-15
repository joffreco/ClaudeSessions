namespace ClaudeSessions.Core.Domain;

/// <summary>
/// What the program running in a tab can do, so that the rest of the app asks for a capability instead of testing
/// which program runs there.
/// </summary>
/// <param name="SessionRecordedByHook">A hook records the session the tab runs, which may change under it (Claude Code's /clear, /resume).</param>
/// <param name="CanBeOutdated">The program can be older than the one installed, and its tab put to sleep for it.</param>
/// <param name="StopsWithInterrupt">The program stops its answer on Ctrl+C rather than on Escape.</param>
/// <param name="CanRewind">The conversation can go back to an earlier message (/rewind).</param>
/// <param name="HasStarCommands">Conversations offers the program's commands in the ✦ menu beside the field.</param>
/// <param name="ThreadAgentId">
/// The agent id under which the transcript source gives the thread the program keeps of its work beside the
/// conversation (the Fil); null when it keeps none.
/// </param>
/// <param name="CanRefuseFilledField">The program can refuse a prompt because its field holds text, which Conversations then offers to clear.</param>
/// <param name="ProgramName">The name the app gives the program when it speaks of it, such as the one asking a question.</param>
/// <param name="ModelCommand">The command that switches the program's model, followed by the model's name.</param>
/// <param name="RunsOwnerSkills">The program runs the owner's own skills, such as <c>/regard-neuf</c>.</param>
/// <param name="TakesImages">The program reads the images sent with a message.</param>
public sealed record TabKindTraits(
    string ProgramName,
    bool SessionRecordedByHook,
    bool CanBeOutdated,
    bool StopsWithInterrupt,
    bool CanRewind,
    bool HasStarCommands,
    string? ThreadAgentId,
    bool CanRefuseFilledField,
    string ModelCommand,
    bool RunsOwnerSkills,
    bool TakesImages)
{
    /// <summary>The program keeps a thread of its work beside the conversation (the Fil).</summary>
    public bool HasThread => ThreadAgentId is not null;

    /// <summary>Claude Code.</summary>
    public static readonly TabKindTraits Claude = new(
        ProgramName: "Claude",
        SessionRecordedByHook: true,
        CanBeOutdated: true,
        StopsWithInterrupt: false,
        CanRewind: true,
        HasStarCommands: true,
        ThreadAgentId: null,
        CanRefuseFilledField: true,
        ModelCommand: "/model",
        RunsOwnerSkills: true,
        TakesImages: true);

    /// <summary>A chat with the local model through ollama-connector.</summary>
    public static readonly TabKindTraits Ollama = new(
        ProgramName: "Ollama",
        SessionRecordedByHook: false,
        CanBeOutdated: false,
        StopsWithInterrupt: true,
        CanRewind: false,
        HasStarCommands: true,
        ThreadAgentId: "fil",
        CanRefuseFilledField: false,
        ModelCommand: "/modele",
        RunsOwnerSkills: false,
        TakesImages: false);

    /// <summary>Gives the capabilities of a kind of tab.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>Its capabilities.</returns>
    public static TabKindTraits Of(TabKind kind)
    {
        return kind == TabKind.Ollama ? Ollama : Claude;
    }
}
