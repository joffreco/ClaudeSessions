using System.Collections.Generic;

namespace ClaudeSessions.Adapters.Consignes.Markdown;

/// <summary>How the text of a table column lines up.</summary>
public enum TableAlignment
{
    /// <summary>No alignment written: the start of the line.</summary>
    None,

    /// <summary>Against the left edge (<c>:---</c>).</summary>
    Left,

    /// <summary>Centered (<c>:---:</c>).</summary>
    Center,

    /// <summary>Against the right edge (<c>---:</c>).</summary>
    Right,
}

/// <summary>A cell of a table.</summary>
/// <param name="Inlines">Its text.</param>
public sealed record TableCell(IReadOnlyList<MarkdownInline> Inlines);

/// <summary>A row of a table, with as many cells as the table has columns.</summary>
/// <param name="Cells">Its cells, from the left.</param>
/// <param name="IsHeader">True for the header row.</param>
public sealed record TableRow(IReadOnlyList<TableCell> Cells, bool IsHeader);

/// <summary>A pipe table.</summary>
/// <param name="Alignments">The alignment of each column; there are as many as columns.</param>
/// <param name="Rows">Its rows, the header first.</param>
public sealed record TableBlock(IReadOnlyList<TableAlignment> Alignments, IReadOnlyList<TableRow> Rows) : MarkdownBlock;
