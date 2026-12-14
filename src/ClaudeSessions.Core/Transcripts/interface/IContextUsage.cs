using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>How full the context window of each session is, as its program last reported it.</summary>
public interface IContextUsage
{
    /// <summary>Reads the share of the context window a session uses.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The percentage, 0 to 100; null when the program reported none.</returns>
    int? ContextPercentOf(SessionId session);
}
