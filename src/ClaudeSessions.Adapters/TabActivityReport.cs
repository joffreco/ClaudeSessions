using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Adapters;

/// <summary>
/// Reads what claude-sessions-activity prints: <c>transcript=&lt;epoch seconds or empty&gt;</c>, <c>children=&lt;count&gt;</c>,
/// and the optional <c>running=</c> and <c>installed=</c> Claude Code versions.
/// </summary>
public static class TabActivityReport
{
    private const string TranscriptKey = "transcript";
    private const string ChildrenKey = "children";
    private const string RunningKey = "running";
    private const string InstalledKey = "installed";
    private static readonly long LastUnixSecond = DateTimeOffset.MaxValue.ToUnixTimeSeconds();

    /// <summary>Parses the output of the probe.</summary>
    /// <param name="output">Everything the probe wrote on standard output.</param>
    /// <returns>The activity, or null when a line is missing or malformed.</returns>
    public static TabActivity? Parse(string output)
    {
        Dictionary<string, string> values = Lines(output);
        if (!values.TryGetValue(TranscriptKey, out string? transcript) || !values.TryGetValue(ChildrenKey, out string? children))
        {
            return null;
        }
        if (!int.TryParse(children, NumberStyles.None, CultureInfo.InvariantCulture, out int childCount))
        {
            return null;
        }
        string? running = VersionOf(values, RunningKey);
        string? installed = VersionOf(values, InstalledKey);
        if (transcript.Length == 0)
        {
            return new TabActivity(null, childCount, running, installed);
        }
        return long.TryParse(transcript, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) && seconds <= LastUnixSecond
            ? new TabActivity(DateTimeOffset.FromUnixTimeSeconds(seconds), childCount, running, installed)
            : null;
    }

    private static string? VersionOf(Dictionary<string, string> values, string key)
    {
        return values.TryGetValue(key, out string? version) && version.Length > 0 ? version : null;
    }

    private static Dictionary<string, string> Lines(string output)
    {
        return output.Split('\n')
            .Select(line => line.Trim().Split('=', 2))
            .Where(parts => parts.Length == 2)
            .GroupBy(parts => parts[0], StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last()[1], StringComparer.Ordinal);
    }
}
