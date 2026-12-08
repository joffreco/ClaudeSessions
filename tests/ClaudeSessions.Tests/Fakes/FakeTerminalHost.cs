using System.Collections.Generic;
using ClaudeSessions.Core.Application.Dto;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Interfaces;

namespace ClaudeSessions.Tests.Fakes;

/// <summary>Terminal host that runs no process and records each launch and termination, in order.</summary>
public sealed class FakeTerminalHost : ITerminalHost
{
    private readonly List<TabLaunchRequest> _launches = [];
    private readonly List<TabId> _terminations = [];

    /// <summary>Every launch asked, oldest first.</summary>
    public IReadOnlyList<TabLaunchRequest> Launches => _launches;

    /// <summary>Every termination asked, oldest first.</summary>
    public IReadOnlyList<TabId> Terminations => _terminations;

    /// <inheritdoc />
    public void Launch(TabLaunchRequest request)
    {
        _launches.Add(request);
    }

    /// <inheritdoc />
    public void Terminate(TabId tabId)
    {
        _terminations.Add(tabId);
    }
}
