using System;
using System.Threading.Tasks;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>An agent's conversation shown over the view: how to close it, and when it is closed.</summary>
/// <param name="Close">Closes it, as its back button does.</param>
/// <param name="Closed">Completes once it is closed.</param>
internal sealed record AgentPanelHandle(Action Close, Task Closed);
