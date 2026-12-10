namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>The part of one text block that a selection spanning several blocks takes.</summary>
/// <param name="Block">The block's place among the texts of the view, from the top.</param>
/// <param name="Start">The first character taken.</param>
/// <param name="End">The character after the last one taken; greater than <paramref name="Start"/>.</param>
public readonly record struct BlockSelection(int Block, int Start, int End);
