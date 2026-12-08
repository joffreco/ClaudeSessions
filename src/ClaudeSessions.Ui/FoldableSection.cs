using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ClaudeSessions.Adapters.Consignes.Markdown;

namespace ClaudeSessions.Ui;

/// <summary>
/// A drawn section that a chevron before its heading folds and unfolds. It is folded by default when the session
/// marked its heading <c>&lt;!-- folded --&gt;</c>, or when it holds steps and every one is ticked; a check mark
/// after the heading then says the steps are done. A chevron click is remembered and wins over the default.
/// </summary>
public sealed class FoldableSection
{
    /// <summary>Chevron of an unfolded section.</summary>
    public const string Unfolded = "\uE70D";

    /// <summary>Chevron of a folded section.</summary>
    public const string Folded = "\uE76C";

    private const string FoldHint = "Replier cette section";
    private const string UnfoldHint = "Déplier cette section";

    /// <summary>Font of the chevrons.</summary>
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly SectionBlock _section;
    private readonly IFoldingActions _actions;
    private readonly Section _body;
    private readonly TextBlock _chevron;
    private readonly Button _toggle;
    private readonly Run _done;
    private bool _folded;

    /// <summary>Creates the section and shows it in its current fold state.</summary>
    /// <param name="section">The section, read.</param>
    /// <param name="heading">Its heading, drawn.</param>
    /// <param name="body">What follows the heading, drawn.</param>
    /// <param name="actions">What keeps the fold state and tells which steps are ticked.</param>
    public FoldableSection(SectionBlock section, Paragraph heading, IEnumerable<Block> body, IFoldingActions actions)
    {
        _section = section;
        _actions = actions;
        _body = new Section();
        _body.Blocks.AddRange(body);
        _chevron = new TextBlock { FontFamily = IconFont, FontSize = 12 };
        _toggle = ToggleOf(_chevron);
        _toggle.Click += (_, _) => Toggle();
        _done = new Run(" ✓");
        _done.SetResourceReference(TextElement.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        InsertToggle(heading, _toggle);
        Drawn = new Section();
        Drawn.Blocks.Add(heading);
        Drawn.Blocks.Add(_body);
        Refresh();
    }

    /// <summary>Gets the drawn section, its heading and, unless folded, its body.</summary>
    public Section Drawn { get; }

    /// <summary>Gets the chevron before the heading, whose place on screen tells where the heading is.</summary>
    public FrameworkElement Anchor => _toggle;

    /// <summary>Gets the heading's level, from 1.</summary>
    public int Level => _section.Heading.Level;

    /// <summary>Gets the heading's plain text.</summary>
    public string Text => _section.Heading.Text;

    /// <summary>Gets whether the section is folded.</summary>
    public bool IsFolded => _folded;

    /// <summary>Gets whether the section holds steps and every one is ticked.</summary>
    public bool IsDone => Done();

    /// <summary>Shows the section again after a step was ticked or unticked: the default may have changed.</summary>
    public void Refresh()
    {
        bool done = Done();
        Paragraph heading = (Paragraph)Drawn.Blocks.FirstBlock;
        if (done && _done.Parent is null)
        {
            heading.Inlines.Add(_done);
        }
        else if (!done && _done.Parent is not null)
        {
            heading.Inlines.Remove(_done);
        }
        Show(_actions.IsFolded(_section.Heading.Text, ByDefault(done)));
    }

    /// <summary>Folds the section when unfolded, unfolds it when folded, and remembers the choice.</summary>
    public void Toggle()
    {
        bool folded = !_folded;
        _actions.SetFolded(_section.Heading.Text, folded, ByDefault(Done()));
        Show(folded);
    }

    private bool ByDefault(bool done)
    {
        return _section.Heading.Folded || done;
    }

    private bool Done()
    {
        IReadOnlyList<ListItemBlock> tasks = _section.Tasks();
        return tasks.Count > 0 && tasks.All(task => task.TickedInSource || (task.TaskIndex is int index && _actions.IsTicked(index)));
    }

    private void Show(bool folded)
    {
        _folded = folded;
        _chevron.Text = folded ? Folded : Unfolded;
        _toggle.ToolTip = folded ? UnfoldHint : FoldHint;
        if (folded && _body.Parent is not null)
        {
            Drawn.Blocks.Remove(_body);
        }
        else if (!folded && _body.Parent is null)
        {
            Drawn.Blocks.Add(_body);
        }
    }

    private static Button ToggleOf(TextBlock chevron)
    {
        Button toggle = new()
        {
            Content = chevron,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2),
            Margin = new Thickness(0, 0, 6, 0),
            MinWidth = 0,
            MinHeight = 0,
            Cursor = Cursors.Hand,
            Focusable = false,
        };
        toggle.SetResourceReference(Control.ForegroundProperty, "TextFillColorSecondaryBrush");
        return toggle;
    }

    private static void InsertToggle(Paragraph heading, Button toggle)
    {
        InlineUIContainer container = new(toggle) { BaselineAlignment = BaselineAlignment.Center };
        if (heading.Inlines.FirstInline is Inline first)
        {
            heading.Inlines.InsertBefore(first, container);
        }
        else
        {
            heading.Inlines.Add(container);
        }
    }
}
