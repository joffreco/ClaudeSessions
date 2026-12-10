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
/// Draws Markdown blocks as Avalonia controls: selectable text, code blocks with a « Copier » button, lists, quotes,
/// tables. Read only, a task's box shows its state in the source; given a consigne's actions, its tasks tick, its
/// result fields send, and its sections fold under their headings.
/// </summary>
internal static class MarkdownView
{
    private const string CallbackHint = "Cocher cette case prévient la session.";

    /// <summary>Draws a Markdown text.</summary>
    /// <param name="markdown">The text.</param>
    /// <param name="actions">What the user can do in a consigne; null to draw it read only.</param>
    /// <returns>A panel of its blocks.</returns>
    public static StackPanel Of(string markdown, IConsigneActions? actions = null)
    {
        MarkdownDocument document = MarkdownReader.Read(markdown);
        return new Drawing(actions).PanelOf(actions is null ? document.Blocks : SectionBlock.Group(document.Blocks));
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

    // One drawing of a document: the actions of the consigne, if any, and its foldable sections, shown again when a
    // task is ticked, since a section whose steps are all ticked folds by default.
    private sealed class Drawing(IConsigneActions? actions)
    {
        private readonly List<Action> _sections = [];

        public StackPanel PanelOf(IEnumerable<MarkdownBlock> blocks)
        {
            StackPanel panel = new();
            foreach (MarkdownBlock block in blocks)
            {
                panel.Children.Add(BlockOf(block));
            }
            return panel;
        }

        private Control BlockOf(MarkdownBlock block)
        {
            return block switch
            {
                SectionBlock section when actions is not null => SectionOf(section, actions),
                HeadingBlock heading => HeadingOf(heading),
                ParagraphBlock paragraph => TextOf(paragraph.Inlines),
                CodeBlock code => CodeOf(code.Text, code.Language),
                ListBlock list => ListOf(list),
                QuoteBlock quote => QuoteOf(quote),
                TableBlock table => TableOf(table),
                ResultFieldBlock field when actions is not null => ResultFieldOf(field, actions),
                ResultFieldBlock field => new TextBlock { Text = "Résultat à coller : " + field.Name, Margin = new Thickness(0, 0, 0, 8) }.Paint(TextBlock.ForegroundProperty, Palette.Secondary),
                _ => new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8) }.Paint(Border.BackgroundProperty, Palette.Stroke),
            };
        }

        // A heading with a chevron that folds what follows it; a check once every step in it is ticked.
        private StackPanel SectionOf(SectionBlock section, IConsigneActions consigne)
        {
            SelectableTextBlock heading = HeadingOf(section.Heading);
            heading.Margin = new Thickness(0);
            heading.VerticalAlignment = VerticalAlignment.Center;
            PathIcon chevron = Icons.Of(Icons.ChevronDown, 14);
            TextBlock done = new TextBlock { Text = "✓", FontSize = heading.FontSize, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }.Paint(TextBlock.ForegroundProperty, Palette.Success);
            Button toggle = new() { Content = chevron, Width = 28, Height = 28, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-6, 0, 2, 0) };
            toggle.Classes.Add(Look.TextButton);
            DockPanel head = new() { Margin = new Thickness(0, 12, 0, 6) };
            DockPanel.SetDock(toggle, Dock.Left);
            DockPanel.SetDock(done, Dock.Right);
            head.Children.Add(toggle);
            head.Children.Add(done);
            head.Children.Add(heading);
            StackPanel body = PanelOf(section.Blocks);
            StackPanel drawn = new() { Children = { head, body } };
            bool Done()
            {
                IReadOnlyList<ListItemBlock> tasks = section.Tasks();
                return tasks.Count > 0 && tasks.All(task => task.TickedInSource || (task.TaskIndex is int index && consigne.IsTicked(index)));
            }
            bool ByDefault(bool finished) => section.Heading.Folded || finished;
            void Show(bool folded)
            {
                body.IsVisible = !folded;
                chevron.Data = Geometry.Parse(folded ? Icons.ChevronRight : Icons.ChevronDown);
                ToolTip.SetTip(toggle, folded ? "Déplier cette section" : "Replier cette section");
            }
            void Refresh()
            {
                bool finished = Done();
                done.IsVisible = finished;
                Show(consigne.IsFolded(section.Heading.Text, ByDefault(finished)));
            }
            toggle.Click += (_, _) =>
            {
                bool folded = body.IsVisible;
                consigne.SetFolded(section.Heading.Text, folded, ByDefault(Done()));
                Show(folded);
            };
            _sections.Add(Refresh);
            Refresh();
            return drawn;
        }

        private StackPanel ListOf(ListBlock list)
        {
            StackPanel panel = new() { Margin = new Thickness(0, 0, 0, 8) };
            int number = list.Ordered ? Math.Max(list.Start, 1) : 1;
            foreach (ListItemBlock item in list.Items)
            {
                Control marker = item.TaskIndex is int index
                    ? BoxOf(item, index)
                    : new TextBlock { Text = list.Ordered ? $"{number}." : "•", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) };
                number++;
                Grid row = new() { ColumnDefinitions = new ColumnDefinitions(item.Callback && actions is not null ? "28,Auto,*" : "28,0,*") };
                row.Children.Add(marker);
                if (item.Callback && actions is not null)
                {
                    TextBlock bell = new() { Text = "🔔", Margin = new Thickness(0, 0, 4, 0) };
                    ToolTip.SetTip(bell, CallbackHint);
                    Grid.SetColumn(bell, 1);
                    row.Children.Add(bell);
                }
                StackPanel content = PanelOf(item.Blocks);
                Grid.SetColumn(content, 2);
                row.Children.Add(content);
                panel.Children.Add(row);
            }
            return panel;
        }

        // A task's box: read only without actions; else ticked from the state, and ticking it may tell the session.
        private CheckBox BoxOf(ListItemBlock item, int index)
        {
            CheckBox box = new()
            {
                IsChecked = item.TickedInSource || actions?.IsTicked(index) == true,
                IsEnabled = actions is not null && !item.TickedInSource,
                MinWidth = 0,
                Padding = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Top,
            };
            if (actions is null)
            {
                return box;
            }
            if (item.Callback)
            {
                ToolTip.SetTip(box, CallbackHint);
            }
            box.IsCheckedChanged += (_, _) =>
            {
                bool ticked = box.IsChecked == true;
                if (ticked == (item.TickedInSource || actions.IsTicked(index)))
                {
                    return;
                }
                if (!actions.Tick(item, ticked))
                {
                    box.IsChecked = !ticked;
                    return;
                }
                foreach (Action refresh in _sections)
                {
                    refresh();
                }
            };
            return box;
        }

        private Border QuoteOf(QuoteBlock quote)
        {
            return new Border
            {
                Child = PanelOf(quote.Blocks),
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(12, 0, 0, 0),
                Margin = new Thickness(0, 0, 0, 8),
            }.Paint(Border.BorderBrushProperty, Palette.Accent);
        }

        // A field where the user pastes what the session asked for, and sends it.
        private static Border ResultFieldOf(ResultFieldBlock field, IConsigneActions consigne)
        {
            const string SendLabel = "Envoyer à la session";
            TextBox text = new()
            {
                Text = consigne.ResultOf(field.Name),
                AcceptsReturn = true,
                AcceptsTab = true,
                FontFamily = Palette.CodeFont,
                FontSize = Palette.CodeSize,
                TextWrapping = TextWrapping.NoWrap,
                MinHeight = 90,
                MaxHeight = 320,
            };
            Button send = new() { Content = SendLabel, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
            send.IsEnabled = (text.Text ?? "").Trim().Length > 0;
            text.TextChanged += (_, _) =>
            {
                send.IsEnabled = (text.Text ?? "").Trim().Length > 0;
                send.Content = SendLabel;
            };
            send.Click += (_, _) =>
            {
                if (consigne.SendResult(field.Name, text.Text ?? ""))
                {
                    send.Content = $"Envoyé ✓ {DateTime.Now:HH:mm}";
                }
            };
            StackPanel panel = new()
            {
                Children =
                {
                    new TextBlock { Text = "Résultat à coller : " + field.Name, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) },
                    text,
                    send,
                },
            };
            return new Border
            {
                Child = panel,
                Padding = new Thickness(10),
                CornerRadius = new CornerRadius(Look.RadiusSmall),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 4, 0, 12),
            }.Paint(Border.BorderBrushProperty, Palette.Accent);
        }
    }

    private static SelectableTextBlock HeadingOf(HeadingBlock heading)
    {
        SelectableTextBlock text = TextOf(heading.Inlines);
        text.FontSize = heading.Level switch { 1 => 19, 2 => 17, _ => 16 };
        text.FontWeight = FontWeight.SemiBold;
        text.Margin = new Thickness(0, 14, 0, 6);
        return text.Paint(TextBlock.ForegroundProperty, Palette.Heading);
    }

    private static SelectableTextBlock TextOf(IReadOnlyList<MarkdownInline> inlines)
    {
        SelectableTextBlock text = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Inlines = [] };
        foreach (MarkdownInline inline in inlines)
        {
            text.Inlines.Add(InlineOf(text, inline));
        }
        return text;
    }

    // Bold in the color that sets lead-ins apart, code in its own color over a faint background, links in the accent.
    private static Inline InlineOf(Control host, MarkdownInline inline)
    {
        if (inline.Style.HasFlag(InlineStyle.LineBreak))
        {
            return new LineBreak();
        }
        Run run = new(inline.Text);
        if (inline.Style.HasFlag(InlineStyle.Bold))
        {
            run.FontWeight = FontWeight.SemiBold;
            Tint(run, host, TextElement.ForegroundProperty, Palette.Strong);
        }
        if (inline.Style.HasFlag(InlineStyle.Italic))
        {
            run.FontStyle = FontStyle.Italic;
        }
        if (inline.Style.HasFlag(InlineStyle.Code))
        {
            run.FontFamily = Palette.CodeFont;
            run.FontSize = Palette.CodeSize;
            Tint(run, host, TextElement.ForegroundProperty, Palette.InlineCode);
            Tint(run, host, TextElement.BackgroundProperty, Palette.InlineCodeBackground);
        }
        if (inline.Style.HasFlag(InlineStyle.Link))
        {
            run.TextDecorations = TextDecorations.Underline;
            Tint(run, host, TextElement.ForegroundProperty, Palette.Accent);
        }
        return run;
    }

    private static void Tint(Run run, Control host, AvaloniaProperty property, string key)
    {
        run.Bind(property, host.GetResourceObservable(key));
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
