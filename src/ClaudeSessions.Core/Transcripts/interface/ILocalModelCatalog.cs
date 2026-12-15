using System.Collections.Generic;
using System.Threading.Tasks;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>The models the local model's server offers to its chat tabs.</summary>
public interface ILocalModelCatalog
{
    /// <summary>Lists the models the chat can run, the one chosen marked current.</summary>
    /// <returns>The models, sorted by name; null when the server cannot be reached.</returns>
    Task<IReadOnlyList<ModelChoice>?> ListAsync();
}
