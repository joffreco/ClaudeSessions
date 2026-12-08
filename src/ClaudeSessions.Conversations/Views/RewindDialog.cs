using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Views;

/// <summary>
/// Asks where to take a session back to, and what to restore, as the <c>/rewind</c> menu of Claude Code does: the
/// user's messages, the last one first, then the conversation, the code or both.
/// </summary>
internal sealed class RewindDialog : Window
{
    private readonly ListBox _messages = new() { MinHeight = 220, MaxHeight = 360 };
    private readonly RadioButton _both = new() { Content = "La conversation et le code", Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton _conversation = new() { Content = "La conversation seulement", Margin = new Thickness(0, 2, 0, 2), IsChecked = true };
    private readonly RadioButton _code = new() { Content = "Le code seulement", Margin = new Thickness(0, 2, 0, 2) };

    private RewindDialog(IReadOnlyList<UserPrompt> prompts, int selected)
    {
        Title = "Revenir en arrière";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(StyleProperty, typeof(Window));
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        for (int index = prompts.Count - 1; index >= 0; index--)
        {
            _messages.Items.Add(new ListBoxItem { Content = Line(prompts[index]), Tag = index, ToolTip = prompts[index].Text });
        }
        _messages.SelectedIndex = prompts.Count - 1 - selected;
        _messages.Loaded += (_, _) => (_messages.ItemContainerGenerator.ContainerFromIndex(_messages.SelectedIndex) as ListBoxItem)?.Focus();
        _messages.MouseDoubleClick += (_, _) => Confirm();
        Button go = new() { Content = "Revenir", IsDefault = true, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
        go.SetResourceReference(StyleProperty, "AccentButtonStyle");
        go.Click += (_, _) => Confirm();
        Button cancel = new() { Content = "Annuler", IsCancel = true, MinWidth = 100 };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(go);
        buttons.Children.Add(cancel);
        TextBlock where = new() { Text = "Revenir à avant ce message :", Margin = new Thickness(0, 0, 0, 8) };
        TextBlock what = new() { Text = "Restaurer :", Margin = new Thickness(0, 16, 0, 4) };
        TextBlock warning = new()
        {
            Text = "Le code restauré revient à l'état de ce moment, y compris pour les changements faits depuis par une autre session ; les commandes Bash ne sont pas annulées.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Margin = new Thickness(0, 8, 0, 0),
        };
        warning.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        StackPanel content = new() { Margin = new Thickness(20) };
        foreach (UIElement element in new UIElement[] { where, _messages, what, _conversation, _both, _code, warning, buttons })
        {
            content.Children.Add(element);
        }
        Content = content;
    }

    /// <summary>Asks where to go back to and what to restore.</summary>
    /// <param name="owner">The window that asks.</param>
    /// <param name="prompts">The user's messages in the conversation shown, the first one first.</param>
    /// <param name="selected">The position of the message selected at first among them.</param>
    /// <returns>The position of the chosen message and what to restore, or null when cancelled.</returns>
    public static (int Index, RewindMode Mode)? Ask(Window owner, IReadOnlyList<UserPrompt> prompts, int selected)
    {
        RewindDialog dialog = new(prompts, Math.Clamp(selected, 0, prompts.Count - 1)) { Owner = owner };
        if (dialog.ShowDialog() != true || dialog._messages.SelectedItem is not ListBoxItem { Tag: int index })
        {
            return null;
        }
        RewindMode mode = dialog._both.IsChecked == true ? RewindMode.CodeAndConversation
            : dialog._code.IsChecked == true ? RewindMode.Code
            : RewindMode.Conversation;
        return (index, mode);
    }

    private void Confirm()
    {
        if (_messages.SelectedItem is ListBoxItem)
        {
            DialogResult = true;
        }
    }

    // The message's first line, shortened, after its time.
    private static string Line(UserPrompt prompt)
    {
        string first = prompt.Text.Trim().Split('\n')[0].Trim();
        if (first.Length > 90)
        {
            first = string.Concat(first.AsSpan(0, 90), "…");
        }
        string time = prompt.Timestamp is DateTimeOffset moment ? moment.LocalDateTime.ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + "   " : "";
        return time + (first.Length > 0 ? first : prompt.Text.Split('\n').FirstOrDefault(line => line.Trim().Length > 0)?.Trim() ?? "");
    }
}
