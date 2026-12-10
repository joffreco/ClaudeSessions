namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>A place in the text of a conversation shown: a text block, in the order of the view, and a character in it.</summary>
/// <param name="Block">The block's place among the texts of the view, from the top.</param>
/// <param name="Index">The character before which the place stands, from 0 to the block's length.</param>
public readonly record struct TextPoint(int Block, int Index);
