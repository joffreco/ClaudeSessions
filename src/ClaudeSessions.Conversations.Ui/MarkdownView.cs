using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using ClaudeSessions.Adapters.Consignes.Markdown;
using MarkdownTableRow = ClaudeSessions.Adapters.Consignes.Markdown.TableRow;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Draws Markdown blocks as Avalonia controls, read only: selectable text, code blocks with a « Copier » button,
/// lists, quotes, tables; a task's box shows its state in the source.
/// </summary>
internal static class MarkdownView
{
    /// <summary>Draws a Markdown text.</summary>
    /// <param name="markdown">The text.</param>
    /// <returns>A panel of its blocks.</returns>
    public static StackPanel Of(string markdown)
    {
        return PanelOf(MarkdownReader.Read(markdown).Blocks);
    }

    /// <summary>
    /// Draws a block of code: a header with its language and « Copier », the code, and « Copier » again under a long
    /// block, so that it is at hand at both ends. A right click or a long press copies the selection or the block.
    /// </summary>
    /// <param name="text">The code.</param>
    /// <param name="language">The language the fence names, shown in the header; empty for none.</param>
    /// <returns>The block.</returns>
    public static Control CodeOf(string text, string language = "")
    {
        const int LongBlock = 15;
        string whole = text.TrimEnd('\n');
        SelectableTextBlock code = new()
        {
            Text = whole,
            FontFamily = Palette.CodeFont,
            FontSize = Palette.CodeSize,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(10, 0, 10, 8),
        };
        // A computer scrolls with a scroll bar; a phone slides the code under the finger.
        Control lines = Look.IsDesktop
            ? new ScrollViewer
            {
                Content = code,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            }
            : new CodePan(code);
        MenuFlyout menu = Copying.Menu(code, "Copier le bloc", () => whole);
        code.ContextFlyout = menu;
        // « Copier » sits on its own row above the code, which it used to cover at the end of the first line.
        Grid header = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(10, 2, 2, 0) };
        header.Children.Add(new TextBlock
        {
            Text = language,
            FontFamily = Palette.CodeFont,
            FontSize = Look.CaptionSize,
            VerticalAlignment = VerticalAlignment.Center,
        }.Paint(TextBlock.ForegroundProperty, Palette.Tertiary));
        Button copy = Copying.Button(() => whole);
        Grid.SetColumn(copy, 1);
        header.Children.Add(copy);
        StackPanel stack = new() { Children = { header, lines } };
        if (whole.Count(c => c == '\n') + 1 >= LongBlock)
        {
            Button again = Copying.Button(() => whole);
            again.HorizontalAlignment = HorizontalAlignment.Right;
            again.Margin = new Thickness(0, 0, 2, 2);
            stack.Children.Add(again);
        }
        return new Border
        {
            Child = stack,
            ContextFlyout = menu,
            CornerRadius = new CornerRadius(Look.RadiusSmall),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 4, 0, 12),
        }.Paint(Border.BackgroundProperty, Palette.Card).Paint(Border.BorderBrushProperty, Palette.Stroke);
    }

    private static StackPanel PanelOf(IEnumerable<MarkdownBlock> blocks)
    {
        StackPanel panel = new();
        foreach (MarkdownBlock block in blocks)
        {
            panel.Children.Add(BlockOf(block));
        }
        return panel;
    }

    private static Control BlockOf(MarkdownBlock block)
    {
        return block switch
        {
            HeadingBlock heading => HeadingOf(heading),
            ParagraphBlock paragraph => TextOf(paragraph.Inlines),
            CodeBlock code => CodeOf(code.Text, code.Language),
            ListBlock list => ListOf(list),
            QuoteBlock quote => QuoteOf(quote),
            TableBlock table => TableOf(table),
            ResultFieldBlock field => new TextBlock { Text = "Résultat à coller : " + field.Name, Margin = new Thickness(0, 0, 0, 8) }.Paint(TextBlock.ForegroundProperty, Palette.Secondary),
            _ => new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8) }.Paint(Border.BackgroundProperty, Palette.Stroke),
        };
    }

    private static SelectableTextBlock HeadingOf(HeadingBlock heading)
    {
        SelectableTextBlock text = TextOf(heading.Inlines);
        text.FontSize = heading.Level switch { 1 => 19, 2 => 17, _ => 16 };
        text.FontWeight = FontWeight.SemiBold;
        text.Margin = new Thickness(0, 14, 0, 6);
        return text;
    }

    private static SelectableTextBlock TextOf(IReadOnlyList<MarkdownInline> inlines)
    {
        SelectableTextBlock text = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Inlines = [] };
        foreach (MarkdownInline inline in inlines)
        {
            text.Inlines.Add(InlineOf(inline));
        }
        return text;
    }

    private static Inline InlineOf(MarkdownInline inline)
    {
        if (inline.Style.HasFlag(InlineStyle.LineBreak))
        {
            return new LineBreak();
        }
        Run run = new(inline.Text);
        if (inline.Style.HasFlag(InlineStyle.Bold))
        {
            run.FontWeight = FontWeight.SemiBold;
        }
        if (inline.Style.HasFlag(InlineStyle.Italic))
        {
            run.FontStyle = FontStyle.Italic;
        }
        if (inline.Style.HasFlag(InlineStyle.Code))
        {
            run.FontFamily = Palette.CodeFont;
            run.FontSize = Palette.CodeSize;
        }
        if (inline.Style.HasFlag(InlineStyle.Link))
        {
            run.TextDecorations = TextDecorations.Underline;
        }
        return run;
    }

    private static StackPanel ListOf(ListBlock list)
    {
        StackPanel panel = new() { Margin = new Thickness(0, 0, 0, 8) };
        int number = list.Ordered ? Math.Max(list.Start, 1) : 1;
        foreach (ListItemBlock item in list.Items)
        {
            Control marker = item.TaskIndex is not null
                ? new CheckBox { IsChecked = item.TickedInSource, IsEnabled = false, MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top }
                : new TextBlock { Text = list.Ordered ? $"{number}." : "•", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) };
            number++;
            Grid row = new() { ColumnDefinitions = new ColumnDefinitions("28,*") };
            row.Children.Add(marker);
            StackPanel content = PanelOf(item.Blocks);
            Grid.SetColumn(content, 1);
            row.Children.Add(content);
            panel.Children.Add(row);
        }
        return panel;
    }

    private static Border QuoteOf(QuoteBlock quote)
    {
        return new Border
        {
            Child = PanelOf(quote.Blocks),
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12, 0, 0, 0),
            Margin = new Thickness(0, 0, 0, 8),
        }.Paint(Border.BorderBrushProperty, Palette.Accent);
    }

    // Columns share the width in proportion to their longest text, within bounds, so that a column of numbers
    // stays narrow and a column of sentences wraps its text instead of overflowing.
    private static Border TableOf(TableBlock table)
    {
        Grid grid = new();
        for (int column = 0; column < table.Alignments.Count; column++)
        {
            int longest = table.Rows.Max(row => row.Cells[column].Inlines.Sum(inline => inline.Text.Length));
            grid.ColumnDefinitions.Add(new ColumnDefinition(Math.Clamp(longest, 4, 40), GridUnitType.Star));
        }
        for (int index = 0; index < table.Rows.Count; index++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            AddRow(grid, table.Rows[index], index, table.Alignments);
        }
        return new Border { Child = grid, BorderThickness = new Thickness(1, 1, 0, 0), Margin = new Thickness(0, 4, 0, 12) }.Paint(Border.BorderBrushProperty, Palette.Stroke);
    }

    private static void AddRow(Grid grid, MarkdownTableRow row, int index, IReadOnlyList<TableAlignment> alignments)
    {
        for (int column = 0; column < row.Cells.Count; column++)
        {
            SelectableTextBlock text = TextOf(row.Cells[column].Inlines);
            text.Margin = new Thickness(0);
            text.TextAlignment = alignments[column] switch
            {
                TableAlignment.Center => TextAlignment.Center,
                TableAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Left,
            };
            if (row.IsHeader)
            {
                text.FontWeight = FontWeight.SemiBold;
            }
            Border cell = new Border { Child = text, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(8, 4, 8, 4) }.Paint(Border.BorderBrushProperty, Palette.Stroke);
            if (row.IsHeader)
            {
                cell.Paint(Border.BackgroundProperty, Palette.Card);
            }
            Grid.SetRow(cell, index);
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }
    }
}
