using System;
using System.Collections.Generic;
using System.Text;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// A selection dragged across the text blocks of a conversation, which a text control only selects one at a time:
/// the part each block takes, and the text it copies.
/// </summary>
public static class SpanSelectionRules
{
    /// <summary>Between two blocks of the same message.</summary>
    public const string BlockSeparator = "\n";

    /// <summary>Between two messages.</summary>
    public const string MessageSeparator = "\n\n";

    /// <summary>Gives the part of each block between where the drag started and where it is.</summary>
    /// <param name="anchor">Where the drag started.</param>
    /// <param name="focus">Where it is, before or after the anchor.</param>
    /// <param name="lengthOf">The length of a block's text, by its place.</param>
    /// <returns>
    /// The parts, from the top: the block where the selection starts from its start, those between it and the end
    /// whole, the last up to the end; blocks that take nothing are left out.
    /// </returns>
    public static IReadOnlyList<BlockSelection> Ranges(TextPoint anchor, TextPoint focus, Func<int, int> lengthOf)
    {
        (TextPoint first, TextPoint last) = Before(anchor, focus) ? (anchor, focus) : (focus, anchor);
        List<BlockSelection> parts = [];
        for (int block = first.Block; block <= last.Block; block++)
        {
            int length = Math.Max(0, lengthOf(block));
            int start = block == first.Block ? Math.Clamp(first.Index, 0, length) : 0;
            int end = block == last.Block ? Math.Clamp(last.Index, 0, length) : length;
            if (end > start)
            {
                parts.Add(new BlockSelection(block, start, end));
            }
        }
        return parts;
    }

    /// <summary>Gives the text a selection copies.</summary>
    /// <param name="parts">The parts, from the top, as <see cref="Ranges"/> gives them.</param>
    /// <param name="textOf">The text of a block, by its place.</param>
    /// <param name="messageOf">The message a block belongs to, by its place.</param>
    /// <returns>
    /// The parts' texts, joined by <see cref="BlockSeparator"/> within a message and by
    /// <see cref="MessageSeparator"/> between two messages.
    /// </returns>
    public static string Text(IReadOnlyList<BlockSelection> parts, Func<int, string> textOf, Func<int, int> messageOf)
    {
        StringBuilder text = new();
        for (int index = 0; index < parts.Count; index++)
        {
            BlockSelection part = parts[index];
            if (index > 0)
            {
                text.Append(messageOf(part.Block) == messageOf(parts[index - 1].Block) ? BlockSeparator : MessageSeparator);
            }
            string block = textOf(part.Block);
            int start = Math.Min(part.Start, block.Length);
            text.Append(block, start, Math.Min(part.End, block.Length) - start);
        }
        return text.ToString();
    }

    private static bool Before(TextPoint one, TextPoint other)
    {
        return one.Block < other.Block || (one.Block == other.Block && one.Index <= other.Index);
    }
}
