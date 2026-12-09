using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Opens a subagent's conversation from wherever it is named: its row under the activity line, or the line of the
/// call that started it. The request bubbles up to the view, which shows the conversation.
/// </summary>
internal static class AgentLink
{
    /// <summary>The request to open an agent's conversation.</summary>
    public static readonly RoutedEvent<AgentLinkEventArgs> OpenEvent =
        RoutedEvent.Register<AgentLinkEventArgs>("OpenAgent", RoutingStrategies.Bubble, typeof(AgentLink));

    /// <summary>A button under a call that started a subagent, opening its conversation.</summary>
    /// <param name="agentId">The agent's id.</param>
    /// <returns>The button.</returns>
    public static Button Button(string agentId)
    {
        Button button = new() { Content = Wording.OpenAgent, Margin = new Avalonia.Thickness(0, 4, 0, 0) };
        button.Click += (_, _) => button.RaiseEvent(new AgentLinkEventArgs(agentId));
        return button;
    }
}
