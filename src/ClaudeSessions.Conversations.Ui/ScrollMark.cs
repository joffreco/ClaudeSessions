namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Where a conversation was left scrolled up: the entry at the top of the view, found again by its signature near
/// the same distance from the end, and how far the view had scrolled into it. Pixels alone would not do, since the
/// thread is drawn anew on the way back and older entries may have come above.
/// </summary>
/// <param name="Signature">The entry's signature, as Wording.Signature gives it.</param>
/// <param name="FromEnd">How many entries came after it in the conversation.</param>
/// <param name="Offset">How far the top of the view was below the top of the entry, in pixels.</param>
internal sealed record ScrollMark(string Signature, int FromEnd, double Offset);
