using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// A dialog of Claude Code drawn above the field, so that it is answered from Conversations: a question with its
/// choices, a plan to approve or to change, or the permission to run a tool. The terminal shows the same dialog, and
/// the first answer wins. The same card as Conversations on Windows, in Avalonia.
/// </summary>
internal static class PromptCard
{
    private const double CardMaxHeight = 420;

    /// <summary>Draws a dialog.</summary>
    /// <param name="prompt">The dialog.</param>
    /// <param name="asker">The name of the program asking, as the card speaks of it.</param>
    /// <param name="answer">Sends an answer to the program.</param>
    /// <param name="approvePlan">Approves a plan, in auto mode when true.</param>
    /// <param name="complain">Says what is missing, under the field.</param>
    /// <returns>The card.</returns>
    public static Border Create(PermissionPrompt prompt, string asker, Action<PermissionAnswer> answer, Action<bool> approvePlan, Action<string> complain)
    {
        StackPanel content = prompt.IsQuestion ? Questions(prompt, asker, answer, complain)
            : prompt.IsPlan ? Plan(prompt, answer, approvePlan, complain)
            : Permission(prompt, asker, answer);
        return new Border
        {
            Child = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = CardMaxHeight },
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(0, 4, 0, 8),
        }.Paint(Border.BackgroundProperty, Palette.Card).Paint(Border.BorderBrushProperty, Palette.AnswerRule);
    }

    // Each question with its choices, as radio buttons or boxes to tick, and « Autre » with a field for free text.
    private static StackPanel Questions(PermissionPrompt prompt, string asker, Action<PermissionAnswer> answer, Action<string> complain)
    {
        StackPanel panel = new();
        panel.Children.Add(Title(asker + " te pose " + (prompt.Questions.Count > 1 ? "des questions" : "une question")));
        List<Func<string?>> readers = [];
        for (int index = 0; index < prompt.Questions.Count; index++)
        {
            PromptQuestion question = prompt.Questions[index];
            if (question.Header.Length > 0)
            {
                panel.Children.Add(Secondary(question.Header, new Thickness(0, 10, 0, 0)));
            }
            panel.Children.Add(new TextBlock { Text = question.Question, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) });
            string group = prompt.Id + "-" + index;
            List<(ToggleButton Box, string Label)> choices = [];
            foreach (QuestionOption option in question.Options)
            {
                ToggleButton box = Choice(question.MultiSelect, group, option.Label);
                panel.Children.Add(box);
                if (option.Description.Length > 0)
                {
                    panel.Children.Add(Secondary(option.Description, new Thickness(28, -2, 0, 4)));
                }
                choices.Add((box, option.Label));
            }
            ToggleButton other = Choice(question.MultiSelect, group, "Autre :");
            TextBox otherText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 0, 0, 0), PlaceholderText = "Ta réponse" };
            otherText.TextChanged += (_, _) => other.IsChecked = (otherText.Text ?? "").Trim().Length > 0 || (question.MultiSelect && other.IsChecked == true);
            panel.Children.Add(other);
            panel.Children.Add(otherText);
            readers.Add(() =>
            {
                List<string> picked = [.. choices.Where(choice => choice.Box.IsChecked == true).Select(choice => choice.Label)];
                string typed = (otherText.Text ?? "").Trim();
                if (other.IsChecked == true && typed.Length > 0)
                {
                    picked.Add(typed);
                }
                return picked.Count == 0 ? null : string.Join(", ", picked);
            });
        }
        Button reply = Accent("Répondre");
        reply.Click += (_, _) =>
        {
            Dictionary<string, string> answers = [];
            for (int index = 0; index < prompt.Questions.Count; index++)
            {
                if (readers[index]() is not string chosen)
                {
                    complain("Réponds à chaque question avant d'envoyer.");
                    return;
                }
                answers[prompt.Questions[index].Question] = chosen;
            }
            answer(new PermissionAnswer(prompt.Id, true, Answers: answers));
        };
        panel.Children.Add(Buttons(reply));
        return panel;
    }

    // The plan in Markdown, approved in auto mode or edit by edit, or sent back with what to change.
    private static StackPanel Plan(PermissionPrompt prompt, Action<PermissionAnswer> answer, Action<bool> approvePlan, Action<string> complain)
    {
        StackPanel panel = new();
        panel.Children.Add(Title("Claude propose ce plan"));
        panel.Children.Add(new Border { Child = MarkdownView.Of(prompt.Plan ?? ""), Margin = new Thickness(0, 6, 0, 6) });
        Button auto = Accent("Approuver, en mode auto");
        auto.Click += (_, _) => approvePlan(true);
        Button manual = Plain("Approuver, en validant chaque modification");
        manual.Click += (_, _) => approvePlan(false);
        panel.Children.Add(Buttons(auto, manual));
        panel.Children.Add(Secondary("Ou, ce qu'il faut changer au plan :", new Thickness(0, 10, 0, 2)));
        TextBox change = Comment("Ce qu'il faut changer au plan");
        panel.Children.Add(change);
        Button send = Plain("Demander ces changements");
        send.Click += (_, _) =>
        {
            string text = (change.Text ?? "").Trim();
            if (text.Length == 0)
            {
                complain("Écris d'abord ce qu'il faut changer au plan.");
                return;
            }
            answer(new PermissionAnswer(prompt.Id, false, text));
        };
        panel.Children.Add(Buttons(send));
        return panel;
    }

    // What the tool would do, then Yes, Yes and stop asking when Claude Code offers it, or No with a reason.
    private static StackPanel Permission(PermissionPrompt prompt, string asker, Action<PermissionAnswer> answer)
    {
        StackPanel panel = new();
        panel.Children.Add(Title(asker + " demande l'autorisation : " + prompt.ToolName));
        if (prompt.Details.Length > 0)
        {
            panel.Children.Add(Secondary(prompt.Details, new Thickness(0, 4, 0, 0)));
        }
        if (prompt.Summary.Length > 0)
        {
            panel.Children.Add(new ScrollViewer
            {
                Content = new SelectableTextBlock { Text = prompt.Summary, TextWrapping = TextWrapping.Wrap, FontFamily = Palette.CodeFont, FontSize = Palette.CodeSize },
                MaxHeight = 180,
                Margin = new Thickness(0, 6, 0, 6),
            });
        }
        TextBox reason = Comment("Pourquoi non (facultatif), dit à " + asker);
        Button yes = Accent("Oui");
        yes.Click += (_, _) => answer(new PermissionAnswer(prompt.Id, true));
        Button no = Plain("Non");
        no.Click += (_, _) =>
        {
            string why = (reason.Text ?? "").Trim();
            answer(new PermissionAnswer(prompt.Id, false, why.Length > 0 ? why : null));
        };
        List<Button> buttons = [yes];
        if (prompt.CanRemember)
        {
            Button remember = Plain("Oui, et ne plus demander");
            remember.Click += (_, _) => answer(new PermissionAnswer(prompt.Id, true, Remember: true));
            buttons.Add(remember);
        }
        buttons.Add(no);
        panel.Children.Add(Buttons([.. buttons]));
        panel.Children.Add(Secondary("Pourquoi non (facultatif), dit à Claude avec le refus :", new Thickness(0, 10, 0, 2)));
        panel.Children.Add(reason);
        return panel;
    }

    private static ToggleButton Choice(bool several, string group, string label)
    {
        TextBlock text = new() { Text = label, TextWrapping = TextWrapping.Wrap };
        return several
            ? new CheckBox { Content = text, Margin = new Thickness(0, 2, 0, 2) }
            : new RadioButton { Content = text, GroupName = group, Margin = new Thickness(0, 2, 0, 2) };
    }

    private static TextBlock Title(string text)
    {
        return new TextBlock { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    }

    private static TextBlock Secondary(string text, Thickness margin)
    {
        return new TextBlock { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = margin }.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
    }

    private static TextBox Comment(string hint)
    {
        return new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 36, MaxHeight = 120, PlaceholderText = hint };
    }

    private static Button Accent(string text)
    {
        Button button = Plain(text);
        button.Classes.Add("accent");
        return button;
    }

    private static Button Plain(string text)
    {
        return new Button { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 0, 8, 8), MinHeight = 40 };
    }

    private static WrapPanel Buttons(params Button[] buttons)
    {
        WrapPanel panel = new() { Margin = new Thickness(0, 10, 0, 0), Orientation = Orientation.Horizontal };
        foreach (Button button in buttons)
        {
            panel.Children.Add(button);
        }
        return panel;
    }
}
