using System.Collections.Generic;
using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>The state of the tabs as ClaudeSessions last published it, so that Conversations paints them the same.</summary>
public interface ITabStateSource
{
    /// <summary>Reads the published states.</summary>
    /// <returns>The state of each tab; empty when ClaudeSessions published none.</returns>
    Task<IReadOnlyDictionary<TabId, TabState>> ReadAsync();
}
