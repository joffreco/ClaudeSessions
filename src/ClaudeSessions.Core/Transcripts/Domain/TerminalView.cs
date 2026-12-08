using System.Collections.Generic;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>What a tab's terminal shows, as text, for Conversations to draw a menu of Claude Code and answer it.</summary>
/// <param name="Lines">The rows of the screen, the top one first, without trailing blanks; the blank rows at the bottom left out.</param>
/// <param name="Columns">The width of the terminal, in cells, to draw the rows at the right scale.</param>
public sealed record TerminalView(IReadOnlyList<string> Lines, int Columns);
