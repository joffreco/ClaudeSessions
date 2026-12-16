using System.Collections.Generic;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Adapters.ClaudeCode;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Adapters.OllamaConnector;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// What Conversations reads and sends, on this computer or from another device through the bridge: the same
/// adapters either way, given the local files or <see cref="RemoteFileAccess"/>.
/// </summary>
/// <param name="Tabs">The tabs of the open ClaudeSessions windows, with their current session.</param>
/// <param name="Transcripts">The transcripts of the sessions, read whole for the conversation shown.</param>
/// <param name="Recent">
/// The same transcripts read from their end, shown while the whole of a long one comes; apart, so that this short
/// read never waits behind the whole one.
/// </param>
/// <param name="Commands">The commands carried out by ClaudeSessions.</param>
/// <param name="StatusLines">The status lines of the sessions.</param>
/// <param name="TabStates">The state of the tabs as ClaudeSessions paints them.</param>
/// <param name="Prompts">The dialogs of Claude Code the hook offers, to answer them from Conversations.</param>
/// <param name="Compactions">The compactions under way, as the hook signals them.</param>
public sealed record ConversationServices(
    ConversationTabs Tabs,
    ITranscriptSource Transcripts,
    ITranscriptSource Recent,
    ISessionCommands Commands,
    IStatusLineSource StatusLines,
    ITabStateSource TabStates,
    IPermissionPrompts Prompts,
    ICompactionSignals Compactions)
{
    /// <summary>Gets where the images of a message are saved; null where images cannot be sent.</summary>
    public IImageDrop? Images { get; init; }

    /// <summary>Gets where the window's zoom and list width are kept between runs; null where they are not kept.</summary>
    public IConversationLayoutStore? Layout { get; init; }

    /// <summary>Gets how a WSL path is reached from Windows, to open a tab's folder; null where folders cannot be opened.</summary>
    public System.Func<string, string>? WindowsPathOf { get; init; }

    /// <summary>Gets the consignes the sessions deposit, shown above the messages; null where they cannot be read.</summary>
    public Adapters.Consignes.ConsigneDesk? Consignes { get; init; }

    /// <summary>Gets ollama-local's bench of second opinions, shown in the Banc panel; null where the bridge names no folder for it.</summary>
    public Adapters.Bench.BenchSource? Bench { get; init; }

    /// <summary>Gets the system's voice typing, turned on with Space in the empty field; null where there is none.</summary>
    public IVoiceTyping? VoiceTyping { get; init; }

    /// <summary>Reads the files of this computer.</summary>
    /// <param name="roots">Where the files are.</param>
    /// <param name="commands">The channel to ClaudeSessions, usually its named pipe.</param>
    /// <returns>The services.</returns>
    public static ConversationServices Local(BridgeRoots roots, ISessionCommands commands)
    {
        return Of(roots, LocalFileAccess.Instance, commands) with { IsLocal = true };
    }

    /// <summary>Gets whether the files read are those of this computer, where ClaudeSessions runs.</summary>
    public bool IsLocal { get; init; }

    /// <summary>Reads the files of the computer running ClaudeSessions through the bridge, and sends the commands there.</summary>
    /// <param name="connection">The connection to the bridge.</param>
    /// <param name="roots">Where the files are on that computer, as the bridge said.</param>
    /// <param name="snapshotFolder">Where what was read of the transcripts is kept between starts; none when null.</param>
    /// <returns>The services.</returns>
    public static ConversationServices Remote(BridgeConnection connection, BridgeRoots roots, string? snapshotFolder = null)
    {
        TranscriptSnapshots? snapshots = snapshotFolder is null ? null : new TranscriptSnapshots(snapshotFolder);
        RemoteFileAccess files = new(connection);
        return Of(roots, files, new RemoteSessionCommands(connection), snapshots) with { Images = new RemoteImageDrop(connection), Changes = files };
    }

    /// <summary>
    /// Gets the changes of the files read, through the bridge; null where the files are this computer's own, whose
    /// reads cost little.
    /// </summary>
    public IFileChanges? Changes { get; init; }

    private static ConversationServices Of(BridgeRoots roots, IFileAccess files, ISessionCommands commands, TranscriptSnapshots? snapshots = null)
    {
        SessionKinds kinds = new();
        ITranscriptSource TranscriptsOf()
        {
            Dictionary<TabKind, ITranscriptSource> others = [];
            // A bridge older than the Ollama tabs names no folder for them: their conversation then reads as empty.
            if (roots.Ollama is string ollama)
            {
                others[TabKind.Ollama] = new OllamaTranscriptSource(ollama, files);
            }
            return new TabKindTranscriptSource(kinds, new JsonlTranscriptSource(roots.Projects, files, snapshots), others);
        }
        return new ConversationServices(
            new ConversationTabs(new WorkspaceConversationTabSource(roots.Workspace, files), new HookFileTabSessionSource(roots.SessionRecords, files), kinds),
            TranscriptsOf(),
            TranscriptsOf(),
            commands,
            new StatusLineFiles(roots.StatusLines, files),
            // A bridge older than the published states names no file: no tab state, as before them.
            new TabStateFile(roots.TabStates ?? "", files),
            new PermissionPromptFiles(roots.SessionRecords, files),
            new CompactionSignalFiles(roots.SessionRecords, files))
        {
            Bench = roots.Bench is string bench ? new Adapters.Bench.BenchSource(bench, files) : null,
        };
    }
}
