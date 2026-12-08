using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>The compactions the hook says are under way, one per tab at most.</summary>
public interface ICompactionSignals
{
    /// <summary>Reads the compaction the hook last said started in a tab's session.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>The compaction, or null when the hook told of none.</returns>
    Task<CompactionSignal?> ReadAsync(TabId tabId);
}
