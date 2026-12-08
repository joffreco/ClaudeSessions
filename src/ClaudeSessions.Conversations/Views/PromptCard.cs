using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Ui;

namespace ClaudeSessions.Conversations.Views;

/// <summary>
/// A dialog of Claude Code drawn above the field, so that it is answered from Conversations: a question with its
/// choices, a plan to approve or to change, or the permission to run a tool. The terminal shows the same dialog, and
/// the first answer wins.
/// </summary>
internal static class PromptCard
{
    private const double CardMaxHeight = 420;

    /// <summary>Draws a dialog.</summary>
    /// <param name="prompt">The dialog.</param>
    /// <param name="answer">Sends an answer to Claude Code.</param>
    /// <param name="approvePlan">Approves a plan, in auto mode when true.</param>
    /// <param name="complain">Says what is missing, under the field.</param>
    /// <returns>The card.</returns>
    public static Border Create(PermissionPrompt prompt, Action<PermissionAnswer> answer, Action<bool> approvePlan, Action<string> complain)
    {
        StackPanel content = prompt.IsQuestion ? Questions(prompt, answer, complain)
            : prompt.IsPlan ? Plan(prompt, answer, approvePlan, complain)
            : Permission(prompt, answer);
        Border card = new()
        {
            Child = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = CardMaxHeight },
            BorderThickness = new Thickness(1, 1, 1, 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(24, 8, 24, 0),
            MaxWidth = ConversationDocumentBuilder.ColumnWidth,
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorSecondaryBrush");
        card.SetResourceReference(Border.BorderBrushProperty, Palette.AnswerRuleKey);
        return card;
    }

    // Each question with its choices, as radio buttons or boxes to tick, and « Autre » with a field for free text.
    private static StackPanel Questions(PermissionPrompt prompt, Action<PermissionAnswer> answer, Action<string> complain)
    {
        StackPanel panel = new();
        panel.Children.Add(Title("Claude te pose " + (prompt.Questions.Count > 1 ? "des questions" : "une question")));
        List<Func<string?>> readers = [];
        for (int index = 0; index < prompt.Questions.Count; index++)
        {
            ClaudeQuestion question = prompt.Questions[index];
            if (question.Header.Length > 0)
            {
                panel.Children.Add(Secondary(question.Header, new Thickness(0, 10, 0, 0)));
            }
            panel.Children.Add(new TextBlock { Text = question.Question, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) });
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
            TextBox otherText = new() { MinWidth = 260, Margin = new Thickness(8, 0, 0, 0) };
            otherText.TextChanged += (_, _) => other.IsChecked = otherText.Text.Trim().Length > 0 || (question.MultiSelect && other.IsChecked == true);
            panel.Children.Add(new DockPanel { Children = { other, otherText }, Margin = new Thickness(0, 2, 0, 0) });
            readers.Add(() =>
            {
                List<string> picked = [.. choices.Where(choice => choice.Box.IsChecked == true).Select(choice => choice.Label)];
                if (other.IsChecked == true && otherText.Text.Trim().Length > 0)
                {
                    picked.Add(otherText.Text.Trim());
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
        panel.Children.Add(Secondary("Échap annule la question, comme dans le terminal.", new Thickness(0, 6, 0, 0)));
        return panel;
    }

    // The plan in Markdown, approved in auto mode or edit by edit, or sent back with what to change.
    private static StackPanel Plan(PermissionPrompt prompt, Action<PermissionAnswer> answer, Action<bool> approvePlan, Action<string> complain)
    {
        StackPanel panel = new();
        panel.Children.Add(Title("Claude propose ce plan"));
        panel.Children.Add(new FlowDocumentScrollViewer
        {
            Document = ConversationDocumentBuilder.MarkdownOnly(prompt.Plan ?? ""),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 260,
            Margin = new Thickness(0, 6, 0, 6),
        });
        Button auto = Accent("Approuver, en mode auto");
        auto.Click += (_, _) => approvePlan(true);
        Button manual = new() { Content = "Approuver, en validant chaque modification", Margin = new Thickness(0, 0, 8, 0) };
        manual.Click += (_, _) => approvePlan(false);
        panel.Children.Add(Buttons(auto, manual));
        panel.Children.Add(Secondary("Ou, ce qu'il faut changer au plan :", new Thickness(0, 10, 0, 2)));
        TextBox change = Comment("Ce qu'il faut changer au plan");
        Button send = new() { Content = "Demander ces changements" };
        send.Click += (_, _) =>
        {
            if (change.Text.Trim().Length == 0)
            {
                complain("Écris d'abord ce qu'il faut changer au plan.");
                return;
            }
            answer(new PermissionAnswer(prompt.Id, false, change.Text.Trim()));
        };
        panel.Children.Add(new DockPanel { Children = { Docked(send, Dock.Right), change } });
        return panel;
    }

    // What the tool would do, then Yes, Yes and stop asking when Claude Code offers it, or No with a reason.
    private static StackPanel Permission(PermissionPrompt prompt, Action<PermissionAnswer> answer)
    {
        StackPanel panel = new();
        panel.Children.Add(Title("Claude demande l'autorisation : " + prompt.ToolName));
        if (prompt.Details.Length > 0)
        {
            panel.Children.Add(Secondary(prompt.Details, new Thickness(0, 4, 0, 0)));
        }
        if (prompt.Summary.Length > 0)
        {
            TextBox summary = new()
            {
                Text = prompt.Summary,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = MarkdownDocumentBuilder.CodeFont,
                FontSize = MarkdownDocumentBuilder.CodeSize,
                MaxHeight = 180,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 6, 0, 6),
            };
            panel.Children.Add(summary);
        }
        TextBox reason = Comment("Pourquoi non (facultatif), dit à Claude");
        Button yes = Accent("Oui");
        yes.Click += (_, _) => answer(new PermissionAnswer(prompt.Id, true));
        Button no = new() { Content = "Non", Margin = new Thickness(0, 0, 8, 0) };
        no.Click += (_, _) => answer(new PermissionAnswer(prompt.Id, false, reason.Text.Trim().Length > 0 ? reason.Text.Trim() : null));
        List<Button> buttons = [yes];
        if (prompt.CanRemember)
        {
            Button remember = new() { Content = "Oui, et ne plus demander", Margin = new Thickness(0, 0, 8, 0) };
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
        return several
            ? new CheckBox { Content = label, Margin = new Thickness(0, 2, 0, 2) }
            : new RadioButton { Content = label, GroupName = group, Margin = new Thickness(0, 2, 0, 2) };
    }

    private static TextBlock Title(string text)
    {
        return new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    }

    private static TextBlock Secondary(string text, Thickness margin)
    {
        TextBlock block = new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = margin };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return block;
    }

    private static TextBox Comment(string hint)
    {
        return new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 32, MaxHeight = 120, ToolTip = hint, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static Button Accent(string text)
    {
        Button button = new() { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        return button;
    }

    private static WrapPanel Buttons(params Button[] buttons)
    {
        WrapPanel panel = new() { Margin = new Thickness(0, 10, 0, 0) };
        foreach (Button button in buttons)
        {
            panel.Children.Add(button);
        }
        return panel;
    }

    private static UIElement Docked(UIElement element, Dock dock)
    {
        DockPanel.SetDock(element, dock);
        if (element is FrameworkElement framework)
        {
            framework.Margin = new Thickness(8, 0, 0, 0);
        }
        return element;
    }
}
