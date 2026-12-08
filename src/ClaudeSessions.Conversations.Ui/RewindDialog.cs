using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Asks where to take a session back to, and what to restore, as the <c>/rewind</c> menu of Claude Code does: the
/// user's messages, the last one first, then the conversation, the code or both. Drawn over the view rather than
/// in a window of its own, since a phone has a single view.
/// </summary>
internal static class RewindDialog
{
    /// <summary>Asks where to go back to and what to restore.</summary>
    /// <param name="host">The grid the dialog is drawn over, whole.</param>
    /// <param name="prompts">The user's messages in the conversation shown, the first one first.</param>
    /// <param name="selected">The position of the message selected at first among them.</param>
    /// <returns>The position of the chosen message and what to restore, or null when cancelled.</returns>
    public static Task<(int Index, RewindMode Mode)?> AskAsync(Grid host, IReadOnlyList<UserPrompt> prompts, int selected)
    {
        TaskCompletionSource<(int Index, RewindMode Mode)?> answer = new();
        ListBox messages = new() { MaxHeight = 320, Margin = new Thickness(0, 0, 0, 12) };
        for (int index = prompts.Count - 1; index >= 0; index--)
        {
            messages.Items.Add(new ListBoxItem { Content = new TextBlock { Text = Line(prompts[index]), TextTrimming = TextTrimming.CharacterEllipsis }, Tag = index });
        }
        messages.SelectedIndex = prompts.Count - 1 - Math.Clamp(selected, 0, prompts.Count - 1);
        RadioButton conversation = Choice("La conversation seulement", true);
        RadioButton both = Choice("La conversation et le code", false);
        RadioButton code = Choice("Le code seulement", false);
        Button go = new() { Content = "Revenir" };
        go.Classes.Add("accent");
        Button cancel = new() { Content = "Annuler" };
        StackPanel content = new();
        content.Children.Add(Secondary("Revenir à avant ce message :"));
        content.Children.Add(messages);
        content.Children.Add(Secondary("Restaurer :"));
        content.Children.Add(conversation);
        content.Children.Add(both);
        content.Children.Add(code);
        content.Children.Add(Secondary("Le code restauré revient à l'état de ce moment, y compris pour les changements faits depuis par une autre session ; les commandes Bash ne sont pas annulées."));
        // A touch outside the dialog or Escape cancels, as outside a dialog of the phone.
        Sheet sheet = Sheet.Open(host, "Revenir en arrière", content, [go, cancel], 640, () => answer.TrySetResult(null));

        void Close((int Index, RewindMode Mode)? result)
        {
            sheet.Close();
            answer.TrySetResult(result);
        }

        void Confirm()
        {
            if (messages.SelectedItem is ListBoxItem { Tag: int index })
            {
                Close((index, both.IsChecked == true ? RewindMode.CodeAndConversation : code.IsChecked == true ? RewindMode.Code : RewindMode.Conversation));
            }
        }

        messages.DoubleTapped += (_, _) => Confirm();
        go.Click += (_, _) => Confirm();
        cancel.Click += (_, _) => Close(null);
        messages.Focus();
        return answer.Task;
    }

    private static RadioButton Choice(string label, bool chosen)
    {
        return new RadioButton { Content = label, GroupName = "rewind-mode", IsChecked = chosen, Margin = new Thickness(0, 2, 0, 2) };
    }

    private static TextBlock Secondary(string text)
    {
        return new TextBlock { Text = text, FontSize = Look.CaptionSize, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) }.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
    }

    // The message's first line, shortened, after its time.
    private static string Line(UserPrompt prompt)
    {
        string first = prompt.Text.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? "";
        if (first.Length > 90)
        {
            first = string.Concat(first.AsSpan(0, 90), "…");
        }
        string time = Wording.Time(prompt.Timestamp);
        return time.Length > 0 ? time + "   " + first : first;
    }
}
