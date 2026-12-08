using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Core.Interfaces;

/// <summary>Tells how much of a tab the user sees, as the windows show it right now.</summary>
public interface ITabVisibility
{
    /// <summary>Reads the visibility of a tab.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>Its visibility; <see cref="TabVisibility.Hidden"/> when no open window holds it.</returns>
    TabVisibility VisibilityOf(TabId tabId);
}
