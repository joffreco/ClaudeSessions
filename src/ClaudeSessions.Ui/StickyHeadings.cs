using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClaudeSessions.Ui;

/// <summary>
/// A bar laid over the top of a document viewer that keeps the heading of each section being read in sight: a
/// section whose heading went past the top while its body is still on screen shows there, with its chevron, one
/// line per level. The chevron folds the section and brings its heading back to the top; a click on the text
/// scrolls back to the heading.
/// </summary>
public sealed class StickyHeadings
{
    private const double PageLeft = 24;
    private const double HeadingMargin = 16;

    private readonly FlowDocumentScrollViewer _viewer;
    private readonly IReadOnlyList<FoldableSection> _sections;
    private readonly StackPanel _rows = new();
    private List<FoldableSection> _shown = [];
    private ScrollViewer? _scroller;

    /// <summary>Creates the bar; it follows the viewer's scrolling once the viewer is loaded.</summary>
    /// <param name="viewer">The viewer of the document.</param>
    /// <param name="sections">The document's foldable sections.</param>
    public StickyHeadings(FlowDocumentScrollViewer viewer, IReadOnlyList<FoldableSection> sections)
    {
        _viewer = viewer;
        _sections = sections;
        Bar = new Border { Child = _rows, VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(0, 0, 0, 1), Visibility = Visibility.Collapsed };
        Bar.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        Bar.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        viewer.Loaded += (_, _) => Attach();
    }

    /// <summary>Gets the bar, to place over the top of the viewer.</summary>
    public Border Bar { get; }

    private void Attach()
    {
        if (_scroller is not null || VisualTree.ScrollerOf(_viewer) is not ScrollViewer scroller)
        {
            return;
        }
        _scroller = scroller;
        scroller.ScrollChanged += (_, _) => Refresh();
        Refresh();
    }

    private void Refresh()
    {
        List<FoldableSection> stuck = Stuck();
        if (!stuck.SequenceEqual(_shown))
        {
            Show(stuck);
        }
    }

    private List<FoldableSection> Stuck()
    {
        if (_scroller is not ScrollViewer scroller)
        {
            return [];
        }
        List<(FoldableSection Section, double Top)> placed = _sections
            .Where(section => section.Anchor.IsDescendantOf(scroller))
            .Select(section => (section, TopOf(section, scroller)))
            .OrderBy(pair => pair.Item2)
            .ToList();
        List<FoldableSection> stuck = [];
        for (int index = 0; index < placed.Count; index++)
        {
            (FoldableSection section, double top) = placed[index];
            if (top < 0 && !section.IsFolded && EndsBelowTop(placed, index))
            {
                stuck.Add(section);
            }
        }
        return stuck;
    }

    private static bool EndsBelowTop(List<(FoldableSection Section, double Top)> placed, int index)
    {
        int level = placed[index].Section.Level;
        for (int next = index + 1; next < placed.Count; next++)
        {
            if (placed[next].Section.Level <= level)
            {
                return placed[next].Top > 0;
            }
        }
        return true;
    }

    private static double TopOf(FoldableSection section, ScrollViewer scroller)
    {
        return section.Anchor.TransformToAncestor(scroller).Transform(new Point(0, 0)).Y;
    }

    private void Show(List<FoldableSection> stuck)
    {
        _shown = stuck;
        _rows.Children.Clear();
        foreach (FoldableSection section in stuck)
        {
            _rows.Children.Add(RowOf(section));
        }
        Bar.Visibility = stuck.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private DockPanel RowOf(FoldableSection section)
    {
        Button chevron = new()
        {
            Content = new TextBlock { Text = FoldableSection.Unfolded, FontFamily = FoldableSection.IconFont, FontSize = 12 },
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2),
            Margin = new Thickness(0, 0, 6, 0),
            MinWidth = 0,
            MinHeight = 0,
            Cursor = Cursors.Hand,
            Focusable = false,
            ToolTip = "Replier cette section",
        };
        chevron.SetResourceReference(Control.ForegroundProperty, "TextFillColorSecondaryBrush");
        chevron.Click += (_, _) => Fold(section);
        TextBlock text = new()
        {
            Text = section.Text + (section.IsDone ? " ✓" : ""),
            FontFamily = MarkdownDocumentBuilder.BodyFont,
            FontSize = section.Level == 1 ? 16 : 14,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = "Revenir au titre",
        };
        text.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
        text.MouseLeftButtonUp += (_, _) => ScrollToHeading(section);
        DockPanel row = new() { Margin = new Thickness(PageLeft, 4, 24, 4) };
        DockPanel.SetDock(chevron, Dock.Left);
        row.Children.Add(chevron);
        row.Children.Add(text);
        return row;
    }

    private void Fold(FoldableSection section)
    {
        section.Toggle();
        ScrollToHeading(section);
    }

    private void ScrollToHeading(FoldableSection section)
    {
        _viewer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_scroller is ScrollViewer scroller && section.Anchor.IsDescendantOf(scroller))
            {
                scroller.ScrollToVerticalOffset(scroller.VerticalOffset + TopOf(section, scroller) - HeadingMargin - AncestorRowsHeight(section));
            }
        });
    }

    private double AncestorRowsHeight(FoldableSection section)
    {
        double height = 0;
        for (int index = 0; index < _shown.Count && index < _rows.Children.Count; index++)
        {
            if (_shown[index].Level < section.Level && _rows.Children[index] is FrameworkElement row)
            {
                height += row.ActualHeight + row.Margin.Top + row.Margin.Bottom;
            }
        }
        return height;
    }
}
