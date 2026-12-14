namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>A tool the model called, with its result once it came back.</summary>
/// <param name="Id">The call's identifier.</param>
/// <param name="Name">The tool, such as Bash or Edit.</param>
/// <param name="Input">The call's arguments, as JSON.</param>
/// <param name="Result">What the tool returned; null while it runs.</param>
/// <param name="AgentId">For a call that started a subagent (an Agent call, or a skill forked into an agent), its id once the result came; null otherwise.</param>
/// <param name="AgentInBackground">For such a call, true when the agent runs in the background, the result only saying it was launched.</param>
/// <param name="MessagedAgentId">For a SendMessage call to a subagent, the agent's id; null otherwise, a message to a session included.</param>
/// <param name="InputLength">The length of the whole arguments' JSON, which <paramref name="Input"/> may cut; 0 when unknown.</param>
public sealed record ToolCall(string Id, string Name, string Input, ToolResult? Result, string? AgentId = null, bool AgentInBackground = false, string? MessagedAgentId = null, int InputLength = 0) : AssistantBlock
{
    /// <summary>The length of the arguments' JSON, whole when it was measured.</summary>
    public int MeasuredInput => InputLength > 0 ? InputLength : Input.Length;
}
