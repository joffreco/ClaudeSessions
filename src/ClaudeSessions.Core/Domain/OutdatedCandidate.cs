using System;

namespace ClaudeSessions.Core.Domain;

/// <summary>A running tab whose session could end now without losing a draft or a question, offered to the version check.</summary>
/// <param name="TabId">The tab.</param>
/// <param name="SessionId">Session the tab runs right now.</param>
/// <param name="LastLaunch">When the tab's session was launched; a later launch runs another process.</param>
/// <param name="LastTouched">Last launch, keystroke or look of the user at the tab.</param>
public sealed record OutdatedCandidate(TabId TabId, SessionId SessionId, DateTimeOffset LastLaunch, DateTimeOffset LastTouched);
