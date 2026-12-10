using System;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The color of a tool's name on its line in the thread, by family: commands, edits, reads and searches, agents.
/// A tool of no family keeps the line's grey.
/// </summary>
internal static class ToolColors
{
    private static readonly string[] Commands = ["Bash", "PowerShell", "BashOutput", "KillShell", "Monitor"];
    private static readonly string[] Edits = ["Edit", "Write", "MultiEdit", "NotebookEdit"];
    private static readonly string[] Reads = ["Read", "Grep", "Glob", "LS", "WebFetch", "WebSearch", "ToolSearch"];
    private static readonly string[] Agents = ["Agent", "Task", "Skill", "SendMessage", "Workflow"];

    /// <summary>The palette key of a tool's family.</summary>
    /// <param name="tool">The tool's name, as the transcript records it.</param>
    /// <returns>One of the Palette keys, or null for a tool of no family.</returns>
    public static string? KeyOf(string tool)
    {
        return Array.IndexOf(Commands, tool) >= 0 ? Palette.ToolCommand
            : Array.IndexOf(Edits, tool) >= 0 ? Palette.ToolEdit
            : Array.IndexOf(Reads, tool) >= 0 ? Palette.ToolRead
            : Array.IndexOf(Agents, tool) >= 0 ? Palette.ToolAgent
            : null;
    }
}
