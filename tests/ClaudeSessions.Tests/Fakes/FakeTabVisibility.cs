using System.Collections.Generic;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Interfaces;

namespace ClaudeSessions.Tests.Fakes;

/// <summary>Tab visibility the test sets per tab; an unset tab is hidden.</summary>
public sealed class FakeTabVisibility : ITabVisibility
{
    private readonly Dictionary<TabId, TabVisibility> _visibilities = [];

    /// <summary>Sets how much of a tab the user sees.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="visibility">Its visibility.</param>
    public void Set(TabId tabId, TabVisibility visibility)
    {
        _visibilities[tabId] = visibility;
    }

    /// <inheritdoc />
    public TabVisibility VisibilityOf(TabId tabId)
    {
        return _visibilities.GetValueOrDefault(tabId, TabVisibility.Hidden);
    }
}
