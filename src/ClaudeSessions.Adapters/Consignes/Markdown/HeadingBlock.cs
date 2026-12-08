using System.Collections.Generic;

namespace ClaudeSessions.Adapters.Consignes.Markdown;

/// <summary>A heading.</summary>
/// <param name="Level">Its level, from 1.</param>
/// <param name="Inlines">Its text.</param>
/// <param name="Folded">True when the heading carries the <c>&lt;!-- folded --&gt;</c> mark: the session asks that its section be shown folded.</param>
/// <param name="Text">Its plain text, without the mark.</param>
public sealed record HeadingBlock(int Level, IReadOnlyList<MarkdownInline> Inlines, bool Folded = false, string Text = "") : MarkdownBlock;
