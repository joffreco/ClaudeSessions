using System.Text.Json.Serialization;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>
/// The files the bridge lets another device read, as the computer running ClaudeSessions names them; the
/// device builds its adapters on these paths, and the bridge refuses any path outside them.
/// </summary>
/// <param name="Projects">The ~/.claude/projects folder, holding the transcripts.</param>
/// <param name="StatusLines">The ~/.claude/session-status folder, holding the status lines.</param>
/// <param name="SessionRecords">The folder where the hook records the session of each tab.</param>
/// <param name="Workspace">ClaudeSessions' workspace.json, listing the windows and their tabs.</param>
/// <param name="TabStates">ClaudeSessions' tab-states.json, the state of each tab as it paints it.</param>
/// <param name="Ollama">
/// The ~/ministral/.conversations folder, holding the conversations of the tabs that chat with the local model;
/// null from a bridge older than those tabs. Sent under its former name, which the devices already read.
/// </param>
/// <param name="Bench">
/// The ~/.local/share/ollama-ask folder, where ollama-local's bench of second opinions keeps its answers and notes;
/// null from a bridge older than the bench, which hides the Banc panel.
/// </param>
public sealed record BridgeRoots(string Projects, string StatusLines, string SessionRecords, string Workspace, string TabStates, [property: JsonPropertyName("Ministral")] string? Ollama = null, string? Bench = null);
