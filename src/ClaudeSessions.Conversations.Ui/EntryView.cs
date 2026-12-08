using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// Draws the entries of a conversation: the user's messages as bubbles against the right edge, the replies in
/// Markdown with the final response set apart, the reasoning in full, the tool calls folded, command output as code.
/// </summary>
internal static class EntryView
{
    /// <summary>Width of the column the conversation is read in.</summary>
    public const double ColumnWidth = 780;

    private const double BubbleMaxWidth = 600;
    private const int MaxOutputLength = 4_000;

    /// <summary>Draws one entry.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="final">True when the entry is the final response of its turn.</param>
    /// <returns>Its control.</returns>
    public static Control Of(ConversationEntry entry, bool final)
    {
        return entry switch
        {
            UserPrompt prompt => Bubble(prompt.Text),
            AssistantMessage reply => Reply(reply, final),
            SlashCommand command => Secondary((command.Name + " " + command.Arguments).Trim(), code: true),
            ShellCommand shell => Secondary("! " + shell.Command, code: true),
            CommandOutput output => MarkdownView.CodeOf(output.Text),
            CompactionMarker => Secondary("— Conversation compactée —", centered: true),
            Notice notice => Secondary(notice.Text),
            TurnEnd { Interrupted: true } => Small("Interrompu"),
            TurnEnd { Duration: TimeSpan duration } => Small("Terminé en " + Wording.Duration(duration)),
            _ => new Panel(),
        };
    }

    /// <summary>A message of the user, as a rounded bubble against the right edge of the column.</summary>
    /// <param name="text">The message.</param>
    /// <param name="pending">True for a message sent but not yet recorded, drawn in secondary color.</param>
    /// <returns>The bubble.</returns>
    public static Border Bubble(string text, bool pending = false)
    {
        SelectableTextBlock content = new() { Text = text.Trim('\n'), TextWrapping = TextWrapping.Wrap };
        content.Paint(TextBlock.ForegroundProperty, pending ? Palette.Secondary : Palette.Text);
        return new Border
        {
            Child = content,
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = BubbleMaxWidth,
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(16, 10, 16, 10),
            Margin = new Thickness(48, 16, 0, 10),
        }.Paint(Border.BackgroundProperty, Palette.Bubble);
    }

    /// <summary>A line of secondary text, such as a notice that the conversation is empty.</summary>
    /// <param name="text">The text.</param>
    /// <param name="code">True to write it in the code font.</param>
    /// <param name="centered">True to center it.</param>
    /// <returns>The line.</returns>
    public static SelectableTextBlock Secondary(string text, bool code = false, bool centered = false)
    {
        SelectableTextBlock line = new()
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 6),
            TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left,
        };
        if (code)
        {
            line.FontFamily = Palette.CodeFont;
            line.FontSize = Palette.CodeSize;
        }
        return line.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
    }

    private static TextBlock Small(string text)
    {
        return new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, 2, 0, 2) }.Paint(TextBlock.ForegroundProperty, Palette.Tertiary);
    }

    // A reply: its text written between tool calls is a progress update, drawn smaller; in the final response,
    // the text after the last tool call is set apart, with the time the transcript gives it.
    private static StackPanel Reply(AssistantMessage reply, bool final)
    {
        int lastCall = -1;
        for (int index = 0; index < reply.Blocks.Count; index++)
        {
            if (reply.Blocks[index] is ToolCall)
            {
                lastCall = index;
            }
        }
        StackPanel panel = new();
        List<ToolCall> calls = [];
        StackPanel? answer = null;
        for (int index = 0; index < reply.Blocks.Count; index++)
        {
            AssistantBlock block = reply.Blocks[index];
            if (block is ToolCall call)
            {
                calls.Add(call);
                continue;
            }
            FlushCalls(panel, calls);
            if (block is AssistantThinking thinking)
            {
                panel.Children.Add(Thinking(thinking.Text));
            }
            else if (block is AssistantText text && final && index > lastCall)
            {
                answer ??= FinalResponse(panel, reply.Timestamp);
                answer.Children.Add(MarkdownView.Of(text.Text));
            }
            else if (block is AssistantText progress)
            {
                panel.Children.Add(ProgressUpdate(progress.Text));
            }
        }
        FlushCalls(panel, calls);
        return panel;
    }

    // The final response: the time, then the answer behind a thin, muted rule on the left.
    private static StackPanel FinalResponse(StackPanel panel, DateTimeOffset? timestamp)
    {
        StackPanel answer = new();
        panel.Children.Add(Small(Wording.Time(timestamp)));
        panel.Children.Add(new Border
        {
            Child = answer,
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(16, 4, 0, 2),
            Margin = new Thickness(0, 2, 0, 14),
        }.Paint(Border.BorderBrushProperty, Palette.AnswerRule));
        return answer;
    }

    // A progress update, written between two tool calls: smaller, in the color of the answers, so that a text shown
    // as the last reply keeps its color once another reply follows it.
    private static StackPanel ProgressUpdate(string text)
    {
        StackPanel panel = MarkdownView.Of(text);
        panel.Margin = new Thickness(0, 2, 0, 2);
        TextElement.SetFontSize(panel, Palette.CodeSize);
        return panel.Paint(TextElement.ForegroundProperty, Palette.Text);
    }

    // The reasoning, shown in full: a label, then its Markdown in secondary color behind a rule on the left.
    private static Border Thinking(string text)
    {
        StackPanel panel = new();
        panel.Children.Add(new TextBlock { Text = "Réflexion", FontWeight = FontWeight.SemiBold, FontSize = Palette.CodeSize, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(MarkdownView.Of(text));
        panel.Paint(TextElement.ForegroundProperty, Palette.Secondary);
        return new Border
        {
            Child = panel,
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(12, 2, 0, 2),
            Margin = new Thickness(0, 4, 0, 10),
        }.Paint(Border.BorderBrushProperty, Palette.Tertiary);
    }

    // Consecutive tool calls fold into one line, as in the Claude app.
    private static void FlushCalls(StackPanel panel, List<ToolCall> calls)
    {
        if (calls.Count == 0)
        {
            return;
        }
        StackPanel details = new();
        foreach (ToolCall call in calls)
        {
            details.Children.Add(Call(call));
        }
        TextBlock header = new TextBlock { Text = Wording.CallsHeader(calls), TextWrapping = TextWrapping.Wrap }.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
        panel.Children.Add(new Expander
        {
            Header = header,
            Content = details,
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 4, 0, 8),
        });
        calls.Clear();
    }

    private static StackPanel Call(ToolCall call)
    {
        StackPanel panel = new() { Margin = new Thickness(0, 4, 0, 10) };
        panel.Children.Add(new SelectableTextBlock { Text = call.Name + "  " + Wording.Summary(call.Input), FontFamily = Palette.CodeFont, FontSize = Palette.CodeSize, TextWrapping = TextWrapping.Wrap });
        if (call.Result is { IsError: false, Patch: { Count: > 0 } patch })
        {
            panel.Children.Add(Diff(patch));
        }
        else if (call.Result is ToolResult result)
        {
            SelectableTextBlock output = new()
            {
                Text = Wording.Cut(result.Text, MaxOutputLength),
                FontFamily = Palette.CodeFont,
                FontSize = Palette.CodeSize,
                TextWrapping = TextWrapping.Wrap,
            };
            if (result.IsError)
            {
                output.Paint(TextBlock.ForegroundProperty, Palette.Critical);
            }
            panel.Children.Add(new Border { Child = output, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(10, 6, 10, 6) }.Paint(Border.BackgroundProperty, Palette.Card));
        }
        else
        {
            panel.Children.Add(new TextBlock { Text = "en cours…", Margin = new Thickness(0, 4, 0, 0) }.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        }
        return panel;
    }

    // A file change as the terminal shows it: the line number and its sign in red for a removed line and in
    // green for an added one, the removed text faint, the hunks apart, and a count of each on top.
    private static Border Diff(IReadOnlyList<DiffHunk> patch)
    {
        SelectableTextBlock text = new() { FontFamily = Palette.CodeFont, FontSize = Palette.CodeSize, TextWrapping = TextWrapping.Wrap, Inlines = [] };
        int added = patch.Sum(hunk => hunk.Lines.Count(line => line.StartsWith('+')));
        int removed = patch.Sum(hunk => hunk.Lines.Count(line => line.StartsWith('-')));
        text.Inlines.Add(Colored(text, $"+{added}", Palette.Success));
        text.Inlines.Add(new Run("  "));
        text.Inlines.Add(Colored(text, $"−{removed}", Palette.Critical));
        int width = patch.Max(hunk => Math.Max(hunk.OldStart, hunk.NewStart) + hunk.Lines.Count).ToString(CultureInfo.InvariantCulture).Length;
        foreach (DiffHunk hunk in patch)
        {
            text.Inlines.Add(new LineBreak());
            int oldLine = hunk.OldStart;
            int newLine = hunk.NewStart;
            foreach (string line in hunk.Lines)
            {
                char sign = line.Length > 0 ? line[0] : ' ';
                string body = line.Length > 0 ? line[1..] : "";
                int number = sign == '-' ? oldLine++ : newLine++;
                if (sign == ' ')
                {
                    oldLine++;
                }
                string margin = number.ToString(CultureInfo.InvariantCulture).PadLeft(width) + (sign == ' ' ? "   " : $" {sign} ");
                text.Inlines.Add(new LineBreak());
                switch (sign)
                {
                    case '-':
                        text.Inlines.Add(Colored(text, margin, Palette.Critical));
                        text.Inlines.Add(Colored(text, body, Palette.Tertiary));
                        break;
                    case '+':
                        text.Inlines.Add(Colored(text, margin, Palette.Success));
                        text.Inlines.Add(new Run(body));
                        break;
                    default:
                        text.Inlines.Add(Colored(text, margin, Palette.Tertiary));
                        text.Inlines.Add(Colored(text, body, Palette.Secondary));
                        break;
                }
            }
        }
        return new Border { Child = text, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(10, 6, 10, 6) }.Paint(Border.BackgroundProperty, Palette.Card);
    }

    // A run in one of the theme's colors, looked up from the control that holds it.
    private static Run Colored(Control host, string text, string key)
    {
        Run run = new(text);
        run.Bind(TextElement.ForegroundProperty, host.GetResourceObservable(key));
        return run;
    }
}
