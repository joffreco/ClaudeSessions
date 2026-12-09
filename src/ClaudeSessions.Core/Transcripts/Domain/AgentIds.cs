using System.Text.RegularExpressions;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>
/// The shape of the id Claude Code gives a subagent, <c>a</c> and 16 hexadecimal digits. Only an id of that shape is
/// taken for an agent's, and put in a path: a shell's (<c>b…</c>), a workflow's (<c>w…</c>) or a session's name is not.
/// </summary>
public static partial class AgentIds
{
    /// <summary>Tells whether a text is a subagent's id.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True for <c>a</c> followed by 16 lowercase hexadecimal digits, nothing around them.</returns>
    public static bool IsAgentId(string? text)
    {
        return text is not null && Shape().IsMatch(text);
    }

    [GeneratedRegex(@"^a[0-9a-f]{16}\z")]
    private static partial Regex Shape();
}
