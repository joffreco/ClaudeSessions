using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>A question with a yes and a no, drawn over the view, since a phone has a single view.</summary>
internal static class ConfirmDialog
{
    /// <summary>Asks a question.</summary>
    /// <param name="host">The grid the dialog is drawn over, whole.</param>
    /// <param name="title">The question, short.</param>
    /// <param name="body">What the user needs to answer, on several lines if need be.</param>
    /// <param name="yes">The label of the yes.</param>
    /// <returns>True for yes; false for no, or a touch outside the dialog.</returns>
    public static async Task<bool> AskAsync(Grid host, string title, string body, string yes)
    {
        return await ChooseAsync(host, title, body, [yes]).ConfigureAwait(true) is not null;
    }

    /// <summary>Says why something cannot be done, with a single button that closes the dialog.</summary>
    /// <param name="host">The grid the dialog is drawn over, whole.</param>
    /// <param name="title">What was asked, short.</param>
    /// <param name="body">Why it cannot be done now.</param>
    /// <returns>When the dialog is closed.</returns>
    public static Task TellAsync(Grid host, string title, string body)
    {
        return ChooseAsync(host, title, body, [], "OK");
    }

    /// <summary>Asks a question with several answers, the first one stressed, and a no.</summary>
    /// <param name="host">The grid the dialog is drawn over, whole.</param>
    /// <param name="title">The question, short.</param>
    /// <param name="body">What the user needs to answer, on several lines if need be.</param>
    /// <param name="choices">The labels of the answers.</param>
    /// <returns>The index of the answer chosen; null for no, or a touch outside the dialog.</returns>
    /// <param name="no">The label of the no, which closes the dialog.</param>
    public static Task<int?> ChooseAsync(Grid host, string title, string body, IReadOnlyList<string> choices, string no = "Annuler")
    {
        TaskCompletionSource<int?> answer = new();
        List<Button> buttons = [];
        for (int index = 0; index < choices.Count; index++)
        {
            Button accept = new() { Content = choices[index], Tag = index };
            if (index == 0)
            {
                accept.Classes.Add("accent");
            }
            buttons.Add(accept);
        }
        Button cancel = new() { Content = no };
        buttons.Add(cancel);
        Control text = new SelectableTextBlock { Text = body, TextWrapping = TextWrapping.Wrap, FontSize = Look.BodySize }.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
        Sheet sheet = Sheet.Open(host, title, text, buttons, 560, () => answer.TrySetResult(null));
        foreach (Button button in buttons)
        {
            button.Click += (_, _) =>
            {
                sheet.Close();
                answer.TrySetResult(button.Tag as int?);
            };
        }
        buttons[0].Focus();
        return answer.Task;
    }
}
