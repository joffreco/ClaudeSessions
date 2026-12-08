using System;

namespace ClaudeSessions.Core.Domain;

/// <summary>What a tab's session did lately, as WSL sees it.</summary>
/// <param name="LastTranscriptWrite">Newest write to the transcript of the session or of its subagents; null when none exists.</param>
/// <param name="ChildProcesses">Live child processes of the tab's claude: background commands, monitors, running tools.</param>
/// <param name="RunningVersion">Claude Code version the tab's claude runs; null when unknown.</param>
/// <param name="InstalledVersion">Claude Code version a launch would take now; null when unknown.</param>
public sealed record TabActivity(DateTimeOffset? LastTranscriptWrite, int ChildProcesses, string? RunningVersion = null, string? InstalledVersion = null)
{
    /// <summary>True when both versions are known and the tab runs another one than the installed version.</summary>
    public bool IsOutdated => RunningVersion is not null && InstalledVersion is not null && RunningVersion != InstalledVersion;
}
