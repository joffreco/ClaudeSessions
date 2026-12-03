using System.Collections.Generic;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Core.Interfaces;

/// <summary>Makes the state of ClaudeSessions' tabs known to the apps that show them too.</summary>
public interface ITabStatePublisher
{
    /// <summary>Publishes the state of every open tab, replacing the previous one in one step.</summary>
    /// <param name="states">The state of each tab; a tab left out neither works nor expects anything.</param>
    void Publish(IReadOnlyDictionary<TabId, TabState> states);
}
