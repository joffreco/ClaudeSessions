using System.Collections.Generic;
using ClaudeSessions.Adapters;
using ClaudeSessions.Core.Application.Dto;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Interfaces;
using ClaudeSessions.Terminal;

namespace ClaudeSessions.Windows.Hosting;

/// <summary>
/// Runs the session processes in the terminals of the open windows: each window attaches the terminal of
/// each of its tabs, and the lifecycle service starts and stops them through this host.
/// </summary>
internal sealed class TerminalHost : ITerminalHost
{
    private readonly WslCommandLine _commandLine;
    private readonly Dictionary<TabId, TabTerminal> _terminals = [];

    /// <summary>Creates the host.</summary>
    /// <param name="commandLine">Builds the command line of a tab's session.</param>
    public TerminalHost(WslCommandLine commandLine)
    {
        _commandLine = commandLine;
    }

    /// <summary>Makes the terminal of a tab the one its session runs in.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="terminal">Its terminal.</param>
    public void Attach(TabId tabId, TabTerminal terminal)
    {
        _terminals[tabId] = terminal;
    }

    /// <summary>Forgets the terminal of a tab that left its window; its process is already ended.</summary>
    /// <param name="tabId">The tab.</param>
    public void Detach(TabId tabId)
    {
        _terminals.Remove(tabId);
    }

    /// <inheritdoc />
    public void Launch(TabLaunchRequest request)
    {
        _terminals.GetValueOrDefault(request.TabId)?.Launch(_commandLine.Build(request));
    }

    /// <inheritdoc />
    public void Terminate(TabId tabId)
    {
        _terminals.GetValueOrDefault(tabId)?.Stop();
    }
}
