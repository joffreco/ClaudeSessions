using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// A list of actions as the phone shows its own: a sheet rising from the bottom, one row a finger high per action,
/// an icon then its name and a line of explanation. A touch outside dismisses it.
/// </summary>
internal static class ActionSheet
{
    private const double RowHeight = 64;

    /// <summary>Shows the actions and waits for a choice.</summary>
    /// <param name="host">The grid the sheet is drawn over, whole.</param>
    /// <param name="title">The title of the list.</param>
    /// <param name="actions">The actions, in order.</param>
    /// <returns>The index of the action chosen; null after a touch outside.</returns>
    public static Task<int?> PickAsync(Grid host, string title, IReadOnlyList<QuickAction> actions)
    {
        TaskCompletionSource<int?> choice = new();
        StackPanel rows = new();
        List<Button> buttons = [];
        for (int index = 0; index < actions.Count; index++)
        {
            Button row = Row(actions[index]);
            row.Tag = index;
            buttons.Add(row);
            rows.Children.Add(row);
        }
        Sheet sheet = Sheet.Open(host, title, rows, [], 480, () => choice.TrySetResult(null));
        foreach (Button button in buttons)
        {
            button.Click += (_, _) =>
            {
                sheet.Close();
                choice.TrySetResult(button.Tag as int?);
            };
        }
        return choice.Task;
    }

    /// <summary>A row of the list: the icon in a soft disc, the name, the explanation under it.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The row, a button across the sheet.</returns>
    public static Button Row(QuickAction action)
    {
        Border disc = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(20),
            Child = Icons.Of(action.Icon, 20).Paint(TemplatedControl.ForegroundProperty, Palette.Accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Look.Space4, 0),
        }.Paint(Border.BackgroundProperty, Palette.Bubble);
        StackPanel words = new() { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = action.Label, FontSize = Look.BodySize, FontWeight = FontWeight.Medium }.Paint(TextBlock.ForegroundProperty, Palette.Text));
        words.Children.Add(new TextBlock { Text = action.Detail, FontSize = Look.SmallSize, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        Grid line = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        line.Children.Add(disc);
        Grid.SetColumn(words, 1);
        line.Children.Add(words);
        Button row = new()
        {
            Content = line,
            MinHeight = RowHeight,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(Look.Space3, Look.Space2, Look.Space3, Look.Space2),
            CornerRadius = new CornerRadius(Look.RadiusMedium),
        };
        row.Classes.Add(Look.TextButton);
        Avalonia.Automation.AutomationProperties.SetName(row, action.Label);
        return row;
    }
}
