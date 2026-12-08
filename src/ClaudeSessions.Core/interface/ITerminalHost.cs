using ClaudeSessions.Core.Application.Dto;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Core.Interfaces;

/// <summary>Starts and stops the session process of a tab, with the terminal that shows it.</summary>
public interface ITerminalHost
{
    /// <summary>Starts the session of a tab, ending any process it still runs.</summary>
    /// <param name="request">The tab, its session and its directory.</param>
    void Launch(TabLaunchRequest request);

    /// <summary>Ends the session process of a tab and frees its terminal, without reporting an exit.</summary>
    /// <param name="tabId">The tab.</param>
    void Terminate(TabId tabId);
}
