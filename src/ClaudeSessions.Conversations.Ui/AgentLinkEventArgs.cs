using Avalonia.Interactivity;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>A request to open a subagent's conversation, raised by its row or by the line of the call that started it.</summary>
/// <param name="agentId">The agent's id.</param>
internal sealed class AgentLinkEventArgs(string agentId) : RoutedEventArgs(AgentLink.OpenEvent)
{
    /// <summary>Gets the agent's id.</summary>
    public string AgentId { get; } = agentId;
}
