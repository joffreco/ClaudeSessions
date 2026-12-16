using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Copying from the conversation without selecting by hand, which a long text makes hard, a finger above all, which
/// selects only by long press and handles (<see cref="SpanSelection"/>). A « Copier » button takes a whole block, and a
/// right click on any text, or a long press beside the texts, offers the selection, across several texts when the
/// mouse dragged one, then the whole block or message, always in full.
/// </summary>
internal static class Copying
{
    private static readonly TimeSpan Feedback = TimeSpan.FromSeconds(2);

    /// <summary>A « Copier » button, a finger high on a phone, that says « Copié » for a moment once done.</summary>
    /// <param name="text">The text to copy, read at the press.</param>
    /// <returns>The button.</returns>
    public static Button Button(Func<string> text)
    {
        TextBlock label = new() { Text = "Copier", FontSize = Look.CaptionSize, VerticalAlignment = VerticalAlignment.Center };
        PathIcon icon = Icons.Of(Icons.Copy, 14);
        icon.Margin = new Thickness(0, 0, Look.Space1 + 2, 0);
        StackPanel content = new() { Orientation = Orientation.Horizontal, Children = { icon, label } };
        Button button = new()
        {
            Content = content,
            MinHeight = Look.IsDesktop ? 0 : 36,
            Padding = new Thickness(Look.Space2 + 2, Look.Space1, Look.Space2 + 2, Look.Space1),
            CornerRadius = new CornerRadius(Look.RadiusSmall),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add(Look.TextButton);
        button.Paint(TemplatedControl.ForegroundProperty, Palette.Secondary);
        Avalonia.Automation.AutomationProperties.SetName(button, "Copier");
        button.Click += async (_, _) =>
        {
            if (await ToClipboardAsync(button, text()).ConfigureAwait(true))
            {
                label.Text = "Copié";
                icon.Data = Avalonia.Media.Geometry.Parse(Icons.Check);
                DispatcherTimer.RunOnce(() =>
                {
                    label.Text = "Copier";
                    icon.Data = Avalonia.Media.Geometry.Parse(Icons.Copy);
                }, Feedback);
            }
        };
        return button;
    }

    /// <summary>
    /// Offers, on a right click or a long press on the texts of a control, to copy what is selected in the text
    /// pressed, then the whole. Texts that already offer their own copy are left alone.
    /// </summary>
    /// <param name="root">The control whose texts offer it.</param>
    /// <param name="wholeLabel">The name of the whole in the menu, such as « Copier la réponse ».</param>
    /// <param name="whole">The whole text, in full.</param>
    public static void Offer(Control root, string wholeLabel, Func<string> whole)
    {
        foreach (SelectableTextBlock block in root.GetSelfAndLogicalDescendants().OfType<SelectableTextBlock>())
        {
            if (block.ContextFlyout is null)
            {
                block.ContextFlyout = Menu(block, wholeLabel, whole);
            }
        }
        root.ContextFlyout ??= Menu(null, wholeLabel, whole);
    }

    /// <summary>A menu that copies the selection of a text, when there is one, then the whole.</summary>
    /// <param name="block">The text whose selection is offered; null for none.</param>
    /// <param name="wholeLabel">The name of the whole.</param>
    /// <param name="whole">The whole text.</param>
    /// <returns>The menu, built again at each opening.</returns>
    public static MenuFlyout Menu(SelectableTextBlock? block, string wholeLabel, Func<string> whole)
    {
        MenuFlyout menu = new();
        // The clipboard is the window's, found from the control the menu opened on.
        Visual? Anchor() => (Visual?)block ?? menu.Target;
        void Fill()
        {
            menu.Items.Clear();
            // A selection dragged across several texts copies whole, from whichever of them the menu opens on.
            string selected = block is null ? "" : SpanSelection.Of(block)?.Text() ?? block.SelectedText ?? "";
            if (selected.Length > 0)
            {
                menu.Items.Add(Entry("Copier la sélection", Anchor, () => selected));
            }
            menu.Items.Add(Entry(wholeLabel, Anchor, whole));
        }
        Fill();
        menu.Opening += (_, _) => Fill();
        return menu;
    }

    /// <summary>Puts a text on the clipboard.</summary>
    /// <param name="anchor">A control of the window, to find its clipboard.</param>
    /// <param name="text">The text.</param>
    /// <returns>Whether a clipboard took it.</returns>
    public static async Task<bool> ToClipboardAsync(Visual anchor, string text)
    {
        if (TopLevel.GetTopLevel(anchor)?.Clipboard is not IClipboard clipboard)
        {
            return false;
        }
        try
        {
            await clipboard.SetTextAsync(text).ConfigureAwait(true);
            return true;
        }
        catch (Exception exception) when (exception is ExternalException or TimeoutException)
        {
            // Another program holds Windows' clipboard, which Avalonia has already asked for several times.
            return false;
        }
    }

    private static MenuItem Entry(string header, Func<Visual?> anchor, Func<string> text)
    {
        MenuItem item = new() { Header = header, Icon = Icons.Of(Icons.Copy, 16) };
        item.Click += async (_, _) =>
        {
            if (anchor() is Visual visual)
            {
                await ToClipboardAsync(visual, text()).ConfigureAwait(true);
            }
        };
        return item;
    }
}
