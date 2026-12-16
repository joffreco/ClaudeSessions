using System.Text.Json.Serialization;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Adapters;

/// <summary>Settings of the application, read from settings.json; every value has a default.</summary>
public sealed record AppSettings
{
    /// <summary>Executable started for each tab.</summary>
    public string WslExecutable { get; init; } = "wsl.exe";

    /// <summary>WSL distribution that runs the sessions; empty for the default distribution of WSL.</summary>
    public string Distro { get; init; } = "";

    /// <summary>Home directory of the WSL user.</summary>
    public string WslHome { get; init; } = "/home/joff";

    /// <summary>WSL path of the claude-sessions-tab launcher.</summary>
    public string LauncherPath { get; init; } = "/home/joff/.local/bin/claude-sessions-tab";

    /// <summary>WSL path of the claude-sessions-activity probe, read before a tab is put to sleep.</summary>
    public string ActivityProbePath { get; init; } = "/home/joff/.local/bin/claude-sessions-activity";

    /// <summary>WSL directory of the first tab of a new window.</summary>
    public string DefaultCwd { get; init; } = "/home/joff/Sources";

    /// <summary>Font of the terminals.</summary>
    public string FontFamily { get; init; } = "Cascadia Mono";

    /// <summary>Font size of the terminals, in points.</summary>
    public short FontSize { get; init; } = 11;

    /// <summary>How often the Consignes app reads the consignes folder, in seconds.</summary>
    public int ConsignesPollSeconds { get; init; } = 2;

    /// <summary>TCP port of the bridge through which another device follows and drives the sessions; 0 leaves the bridge off.</summary>
    public int BridgePort { get; init; }

    /// <summary>
    /// WSL path of the launcher of a tab that chats with the local model (ollama-connector, from the ollama-local repo);
    /// read from settings.json under its former name.
    /// </summary>
    [JsonPropertyName("ministralLauncherPath")]
    public string OllamaLauncherPath { get; init; } = "/home/joff/.local/bin/ollama-connector";

    /// <summary>WSL folder where a tab that chats with the local model runs, the only one the model may read and write.</summary>
    public string OllamaCwd => WslHome.TrimEnd('/') + "/ministral";

    /// <summary>Gives the WSL path of the launcher of a kind of tab.</summary>
    /// <param name="kind">The kind of tab.</param>
    /// <returns>ollama-connector for a tab that chats with the local model, claude-sessions-tab otherwise.</returns>
    public string LauncherFor(TabKind kind)
    {
        return kind == TabKind.Ollama ? OllamaLauncherPath : LauncherPath;
    }

    /// <summary>Gives the folder where every tab of a kind runs, when its program has one of its own.</summary>
    /// <param name="kind">The kind of tab.</param>
    /// <returns>The local model's folder for its tabs; null for Claude Code, which runs in the folder chosen for each tab.</returns>
    public string? FixedCwdFor(TabKind kind)
    {
        return kind == TabKind.Ollama ? OllamaCwd : null;
    }

    /// <summary>Address of the Ollama server the local model's tabs chat with, as Windows reaches it.</summary>
    public string OllamaServer { get; init; } = "http://127.0.0.1:11434";

    /// <summary>File where ollama-connector keeps the model chosen with /modele, as Windows sees it.</summary>
    public string OllamaModelFile => WindowsPathOf(WslHome.TrimEnd('/') + "/.config/local-model/model");

    /// <summary>Folder where ollama-connector keeps its conversations, one file per session, as Windows sees it.</summary>
    public string OllamaChatsDirectory => WindowsPathOf(OllamaCwd + "/.conversations");

    /// <summary>Folder where ollama-local's bench of second opinions (ollama-ask --record) keeps its answers and notes, as Windows sees it.</summary>
    public string BenchDirectory => WindowsPathOf(WslHome.TrimEnd('/') + "/.local/share/ollama-ask");

    /// <summary>Folder where the sessions deposit their consignes, as Windows sees it.</summary>
    public string ConsignesDirectory => WindowsPathOf(WslHome.TrimEnd('/') + "/.claude/consignes");

    /// <summary>Folder where Claude Code writes the session transcripts, one subfolder per project, as Windows sees it.</summary>
    public string ProjectsDirectory => WindowsPathOf(WslHome.TrimEnd('/') + "/.claude/projects");

    /// <summary>WSL folder where Conversations saves the images pasted in its field, for the sessions to read.</summary>
    public string SessionImagesFolder => WslHome.TrimEnd('/') + "/.claude/session-images";

    /// <summary>Folder where wsl/claude-sessions-statusline keeps each session's last status line, as Windows sees it.</summary>
    public string StatusLinesDirectory => WindowsPathOf(WslHome.TrimEnd('/') + "/.claude/session-status");

    /// <summary>Converts a WSL path to the path Windows uses to reach it.</summary>
    /// <param name="wslPath">An absolute WSL path.</param>
    /// <returns>The \\wsl.localhost path of the same file.</returns>
    public string WindowsPathOf(string wslPath)
    {
        return @"\\wsl.localhost\" + Distro + wslPath.Replace('/', '\\');
    }
}
