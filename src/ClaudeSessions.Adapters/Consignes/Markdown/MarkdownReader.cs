using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.TaskLists;
using Md = Markdig.Syntax;
using MdTables = Markdig.Extensions.Tables;
using MdInlines = Markdig.Syntax.Inlines;

namespace ClaudeSessions.Adapters.Consignes.Markdown;

/// <summary>
/// Reads a consigne's Markdown with Markdig into the blocks the window draws. Only what a session writes is
/// kept apart: headings, paragraphs, lists and tasks, code, quotations, rules, pipe tables; anything else (raw
/// HTML) is shown as its source text in a code block, so nothing is lost. The <c>&lt;!-- callback --&gt;</c>
/// mark is never shown: on a task, it asks that ticking the task wakes the session. The
/// <c>&lt;!-- folded --&gt;</c> mark is never shown either: on a heading, it asks that its section be shown folded. A
/// <c>&lt;!-- result: &lt;name&gt; --&gt;</c> line becomes a field where the user pastes a result for the session.
/// </summary>
public sealed partial class MarkdownReader
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UseTaskLists().UsePipeTables().Build();

    private readonly string _source;
    private int _tasks;
    private int _results;

    private MarkdownReader(string source)
    {
        _source = source;
    }

    /// <summary>Reads a body.</summary>
    /// <param name="markdown">The Markdown.</param>
    /// <returns>Its blocks and task count.</returns>
    public static MarkdownDocument Read(string markdown)
    {
        MarkdownReader reader = new(markdown);
        IReadOnlyList<MarkdownBlock> blocks = reader.BlocksOf(Markdig.Markdown.Parse(markdown, Pipeline));
        return new MarkdownDocument(blocks, reader._tasks);
    }

    private List<MarkdownBlock> BlocksOf(Md.ContainerBlock container)
    {
        List<MarkdownBlock> blocks = [];
        foreach (Md.Block block in container)
        {
            if (BlockOf(block) is MarkdownBlock converted)
            {
                blocks.Add(converted);
            }
        }
        return blocks;
    }

    private MarkdownBlock? BlockOf(Md.Block block)
    {
        return block switch
        {
            Md.HeadingBlock heading => HeadingOf(heading),
            Md.ParagraphBlock paragraph => new ParagraphBlock(InlinesOf(paragraph.Inline)),
            Md.FencedCodeBlock fenced => new CodeBlock(fenced.Info ?? "", fenced.Lines.ToString()),
            Md.CodeBlock code => new CodeBlock("", code.Lines.ToString()),
            Md.QuoteBlock quote => new QuoteBlock(BlocksOf(quote)),
            Md.ListBlock list => ListOf(list),
            MdTables.Table table => TableOf(table),
            Md.ThematicBreakBlock => new RuleBlock(),
            Md.HtmlBlock html when ResultMark().Match(html.Lines.ToString().Trim()) is { Success: true } mark => ResultFieldOf(mark),
            Md.LinkReferenceDefinitionGroup => null,
            Md.BlankLineBlock => null,
            _ => new CodeBlock("", SourceOf(block)),
        };
    }

    private static HeadingBlock HeadingOf(Md.HeadingBlock heading)
    {
        bool folded = heading.Inline is { } inline && inline.FindDescendants<MdInlines.HtmlInline>().Any(html => FoldedMark().IsMatch(html.Tag));
        return new HeadingBlock(heading.Level, InlinesOf(heading.Inline), folded, PlainTextOf(heading.Inline));
    }

    private ListBlock ListOf(Md.ListBlock list)
    {
        int start = int.TryParse(list.OrderedStart, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 1;
        List<ListItemBlock> items = [];
        foreach (Md.ListItemBlock item in list.OfType<Md.ListItemBlock>())
        {
            TaskList? task = FirstTaskOf(item);
            int? index = task is null ? null : _tasks++;
            MdInlines.ContainerInline? first = FirstInlinesOf(item);
            bool callback = task is not null && first is not null && first.FindDescendants<MdInlines.HtmlInline>().Any(IsCallbackMark);
            items.Add(new ListItemBlock(index, task?.Checked ?? false, BlocksOf(item), callback, PlainTextOf(first)));
        }
        return new ListBlock(list.IsOrdered, start, items);
    }

    // Rows shorter than the widest one get empty cells, so that every row has one cell per column.
    private static TableBlock TableOf(MdTables.Table table)
    {
        List<MdTables.TableRow> rows = table.OfType<MdTables.TableRow>().ToList();
        int columns = rows.Count == 0 ? 0 : rows.Max(row => row.OfType<MdTables.TableCell>().Count());
        List<TableAlignment> alignments = [];
        for (int column = 0; column < columns; column++)
        {
            alignments.Add(column < table.ColumnDefinitions.Count ? AlignmentOf(table.ColumnDefinitions[column].Alignment) : TableAlignment.None);
        }
        List<TableRow> drawn = [];
        foreach (MdTables.TableRow row in rows)
        {
            List<TableCell> cells = row.OfType<MdTables.TableCell>().Select(CellOf).ToList();
            while (cells.Count < columns)
            {
                cells.Add(new TableCell([]));
            }
            drawn.Add(new TableRow(cells, row.IsHeader));
        }
        return new TableBlock(alignments, drawn);
    }

    private static TableAlignment AlignmentOf(MdTables.TableColumnAlign? alignment)
    {
        return alignment switch
        {
            MdTables.TableColumnAlign.Left => TableAlignment.Left,
            MdTables.TableColumnAlign.Center => TableAlignment.Center,
            MdTables.TableColumnAlign.Right => TableAlignment.Right,
            _ => TableAlignment.None,
        };
    }

    // A cell holds paragraphs; their text is joined by a space.
    private static TableCell CellOf(MdTables.TableCell cell)
    {
        List<MarkdownInline> inlines = [];
        foreach (Md.ParagraphBlock paragraph in cell.OfType<Md.ParagraphBlock>())
        {
            if (inlines.Count > 0)
            {
                inlines.Add(new MarkdownInline(" ", InlineStyle.None));
            }
            inlines.AddRange(InlinesOf(paragraph.Inline));
        }
        // Markdig leaves empty literals where it trims the spaces around a cell's text.
        inlines.RemoveAll(inline => inline.Text.Length == 0 && !inline.Style.HasFlag(InlineStyle.LineBreak));
        return new TableCell(inlines);
    }

    private static TaskList? FirstTaskOf(Md.ListItemBlock item)
    {
        return FirstInlinesOf(item)?.FirstChild as TaskList;
    }

    private static MdInlines.ContainerInline? FirstInlinesOf(Md.ListItemBlock item)
    {
        return item.FirstOrDefault() is Md.ParagraphBlock { Inline: { } inline } ? inline : null;
    }

    private static string PlainTextOf(MdInlines.ContainerInline? container)
    {
        return string.Concat(InlinesOf(container).Select(inline => inline.Style.HasFlag(InlineStyle.LineBreak) ? " " : inline.Text)).Trim();
    }

    private static bool IsCallbackMark(MdInlines.HtmlInline html)
    {
        return CallbackMark().IsMatch(html.Tag);
    }

    private static bool IsHiddenMark(MdInlines.HtmlInline html)
    {
        return IsCallbackMark(html) || FoldedMark().IsMatch(html.Tag);
    }

    private ResultFieldBlock ResultFieldOf(Match mark)
    {
        _results++;
        Group name = mark.Groups["name"];
        return new ResultFieldBlock(name.Success ? name.Value : "resultat-" + _results.ToString(CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"^<!--\s*callback\s*-->$")]
    private static partial Regex CallbackMark();

    [GeneratedRegex(@"^<!--\s*folded\s*-->$")]
    private static partial Regex FoldedMark();

    [GeneratedRegex(@"^<!--\s*result(?:\s*:\s*(?<name>[a-z0-9][a-z0-9-]{0,63}))?\s*-->$")]
    private static partial Regex ResultMark();

    private static List<MarkdownInline> InlinesOf(MdInlines.ContainerInline? container)
    {
        List<MarkdownInline> inlines = [];
        if (container is not null)
        {
            AddInlines(inlines, container, InlineStyle.None, null);
        }
        return inlines;
    }

    private static void AddInlines(List<MarkdownInline> inlines, MdInlines.ContainerInline container, InlineStyle style, string? url)
    {
        foreach (MdInlines.Inline inline in container)
        {
            AddInline(inlines, inline, style, url);
        }
    }

    private static void AddInline(List<MarkdownInline> inlines, MdInlines.Inline inline, InlineStyle style, string? url)
    {
        switch (inline)
        {
            case TaskList:
                return;
            case MdInlines.LiteralInline literal:
                inlines.Add(new MarkdownInline(literal.Content.ToString(), style, url));
                return;
            case MdInlines.CodeInline code:
                inlines.Add(new MarkdownInline(code.Content, style | InlineStyle.Code, url));
                return;
            case MdInlines.LineBreakInline lineBreak:
                inlines.Add(lineBreak.IsHard ? new MarkdownInline("", InlineStyle.LineBreak) : new MarkdownInline(" ", style, url));
                return;
            case MdInlines.AutolinkInline autolink:
                inlines.Add(new MarkdownInline(autolink.Url, style | InlineStyle.Link, autolink.Url));
                return;
            case MdInlines.HtmlEntityInline entity:
                inlines.Add(new MarkdownInline(entity.Transcoded.ToString(), style, url));
                return;
            case MdInlines.HtmlInline html when IsHiddenMark(html):
                return;
            case MdInlines.HtmlInline html:
                inlines.Add(new MarkdownInline(html.Tag, style | InlineStyle.Code, url));
                return;
            case MdInlines.EmphasisInline emphasis:
                AddInlines(inlines, emphasis, style | (emphasis.DelimiterCount >= 2 ? InlineStyle.Bold : InlineStyle.Italic), url);
                return;
            case MdInlines.LinkInline link:
                AddInlines(inlines, link, style | InlineStyle.Link, link.Url);
                return;
            case MdInlines.ContainerInline other:
                AddInlines(inlines, other, style, url);
                return;
            default:
                inlines.Add(new MarkdownInline(inline.ToString() ?? "", style, url));
                return;
        }
    }

    private string SourceOf(Md.Block block)
    {
        int start = System.Math.Clamp(block.Span.Start, 0, _source.Length);
        int end = System.Math.Clamp(block.Span.End + 1, start, _source.Length);
        return _source[start..end].TrimEnd('\n', '\r');
    }
}
