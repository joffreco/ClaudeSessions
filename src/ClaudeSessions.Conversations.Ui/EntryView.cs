using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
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
    /// <param name="question">For a final response, the question to recall above its answer, if any.</param>
    /// <returns>Its control.</returns>
    public static Control Of(ConversationEntry entry, bool final, UserPrompt? question = null)
    {
        return entry switch
        {
            UserPrompt prompt => Bubble(prompt.Text),
            AssistantMessage reply => Reply(reply, final, question),
            SlashCommand command => Secondary((command.Name + " " + command.Arguments).Trim(), code: true),
            ShellCommand shell => Secondary("! " + shell.Command, code: true),
            CommandOutput output => MarkdownView.CodeOf(output.Text),
            CompactionMarker => Secondary("— Conversation compactée —", centered: true),
            Notice notice => Secondary(notice.Text),
            AgentMessage message => Agent(message),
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
        }.Paint(Border.BackgroundProperty, Palette.UserBubble);
    }

    /// <summary>A message waiting in Claude Code's queue: a grey bubble, with a word under it saying it waits.</summary>
    /// <param name="text">The message.</param>
    /// <returns>The bubble and its word.</returns>
    public static Control QueuedBubble(string text)
    {
        Border bubble = Bubble(text, pending: true);
        bubble.Margin = new Thickness(48, 16, 0, 2);
        SelectableTextBlock word = Secondary(Wording.Queued);
        word.HorizontalAlignment = HorizontalAlignment.Right;
        word.Margin = new Thickness(0, 0, 8, 10);
        word.FontSize = Look.CaptionSize;
        return new StackPanel { Children = { bubble, word } };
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

    /// <summary>
    /// Shapes standing for a conversation being read, in place of a word: a question on the right, then a reply in
    /// lines of several lengths, twice.
    /// </summary>
    /// <returns>The shapes.</returns>
    public static Control Skeleton()
    {
        StackPanel shapes = new() { Margin = new Thickness(0, Look.Space2, 0, 0) };
        foreach (double[] reply in new[] { new[] { 1, 0.92, 0.97, 0.6 }, new[] { 0.95, 0.8, 0.4 } })
        {
            shapes.Children.Add(Shape(new Border { Width = 180, Height = 36, CornerRadius = new CornerRadius(Look.RadiusLarge / 2), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, Look.Space4) }));
            StackPanel rows = new() { Margin = new Thickness(0, 0, 0, Look.Space4 * 2) };
            foreach (double share in reply)
            {
                // A share of the column's width: the shape in the first of two proportional columns.
                Grid row = new() { ColumnDefinitions = [new ColumnDefinition(share, GridUnitType.Star), new ColumnDefinition(1 - share + 0.001, GridUnitType.Star)], Margin = new Thickness(0, 0, 0, 10) };
                row.Children.Add(Shape(new Border { Height = 12, CornerRadius = new CornerRadius(Look.RadiusSmall) }));
                rows.Children.Add(row);
            }
            shapes.Children.Add(rows);
        }
        return shapes;
    }

    private static Border Shape(Border shape)
    {
        shape.Classes.Add(Look.Skeleton);
        return shape.Paint(Border.BackgroundProperty, Palette.Subtle);
    }

    private static TextBlock Small(string text)
    {
        return new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, 2, 0, 2) }.Paint(TextBlock.ForegroundProperty, Palette.Tertiary);
    }

    // A reply: its text written between tool calls is a progress update, drawn smaller; in the final response,
    // the text after the last tool call is set apart, with the time the transcript gives it.
    private static StackPanel Reply(AssistantMessage reply, bool final, UserPrompt? question)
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
        // The whole answer, in its Markdown, for « Copier la réponse ».
        string answerText = string.Join("\n\n", reply.Blocks.Select((block, index) => (block, index))
            .Where(pair => pair.block is AssistantText && final && pair.index > lastCall)
            .Select(pair => ((AssistantText)pair.block).Text.Trim()));
        for (int index = 0; index < reply.Blocks.Count; index++)
        {
            AssistantBlock block = reply.Blocks[index];
            if (block is ToolCall call)
            {
                calls.Add(call);
                continue;
            }
            FlushCalls(panel, calls, reply);
            if (block is AssistantThinking thinking)
            {
                panel.Children.Add(Thinking(thinking.Text));
            }
            else if (block is AssistantText text && final && index > lastCall)
            {
                answer ??= FinalResponse(panel, reply.Timestamp, question);
                StackPanel part = MarkdownView.Of(text.Text);
                Copying.Offer(part, "Copier la réponse", () => answerText);
                answer.Children.Add(part);
            }
            else if (block is AssistantText progress)
            {
                StackPanel update = ProgressUpdate(progress.Text);
                Copying.Offer(update, "Copier le message", () => progress.Text.Trim());
                panel.Children.Add(update);
            }
        }
        FlushCalls(panel, calls, reply);
        if (answer is not null)
        {
            // Under the answer, as the chat apps put it: the whole answer in one press, however long.
            Button copy = Copying.Button(() => answerText);
            copy.Margin = new Thickness(-Look.Space2, Look.Space2, 0, 0);
            answer.Children.Add(copy);
        }
        return panel;
    }

    // The final response: the time, the question it answers when tools or updates stand between them, then the
    // answer behind a thin, muted rule on the left.
    private static StackPanel FinalResponse(StackPanel panel, DateTimeOffset? timestamp, UserPrompt? question)
    {
        StackPanel answer = new();
        panel.Children.Add(Small(Wording.Time(timestamp)));
        if (question is not null && !string.IsNullOrWhiteSpace(question.Text))
        {
            panel.Children.Add(Recall(question.Text));
        }
        panel.Children.Add(new Border
        {
            Child = answer,
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(16, 4, 0, 2),
            Margin = new Thickness(0, 2, 0, 14),
        }.Paint(Border.BorderBrushProperty, Palette.AnswerRule));
        return answer;
    }

    // The question recalled above its answer: two muted lines at most; a touch or a click shows it whole, another
    // folds it back.
    private const int RecallLines = 2;

    private static TextBlock Recall(string text)
    {
        TextBlock recall = new()
        {
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = RecallLines,
            FontSize = Look.SmallSize,
            Margin = new Thickness(0, 2, 0, 6),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        ToolTip.SetTip(recall, "Afficher ou replier ta question");
        Run label = new("↳ Tu demandais : ");
        label.Bind(TextElement.ForegroundProperty, recall.GetResourceObservable(Palette.Tertiary));
        recall.Inlines!.Add(label);
        recall.Inlines.Add(new Run("« " + text.Trim() + " »"));
        recall.PointerReleased += (_, _) => recall.MaxLines = recall.MaxLines == 0 ? RecallLines : 0;
        return recall.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
    }

    // A progress update, written between two tool calls: in the size and color of the answers, so that a text shown
    // as the last reply looks the same once another reply follows it.
    private static StackPanel ProgressUpdate(string text)
    {
        StackPanel panel = MarkdownView.Of(text);
        panel.Margin = new Thickness(0, 2, 0, 2);
        return panel.Paint(TextElement.ForegroundProperty, Palette.Text);
    }

    // The reasoning, shown in full: a muted label, then its Markdown in the size and color of the answers, behind a
    // rule on the left that sets it apart from them.
    private static Border Thinking(string text)
    {
        StackPanel panel = new();
        panel.Children.Add(new TextBlock { Text = "Réflexion", FontWeight = FontWeight.SemiBold, FontSize = Palette.CodeSize, Margin = new Thickness(0, 0, 0, 4) }
            .Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        panel.Children.Add(MarkdownView.Of(text));
        panel.Paint(TextElement.ForegroundProperty, Palette.Text);
        return new Border
        {
            Child = panel,
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(12, 2, 0, 2),
            Margin = new Thickness(0, 4, 0, 10),
        }.Paint(Border.BorderBrushProperty, Palette.Tertiary);
    }

    // Consecutive tool calls fold into one discreet line, as in the Claude app: a wrench, what was called, its
    // state, and a chevron that unfolds the calls, each on its own line that unfolds its argument and result.
    private static void FlushCalls(StackPanel panel, List<ToolCall> calls, AssistantMessage reply)
    {
        if (calls.Count == 0)
        {
            return;
        }
        Control body;
        if (calls.Count == 1)
        {
            body = Call(calls[0]);
        }
        else
        {
            StackPanel list = new();
            foreach (ToolCall call in calls)
            {
                StackPanel details = Call(call);
                list.Children.Add(Fold(Icons.Tool, Wording.CallLine(call), StateOf([call]), details, code: true, lead: call.Name, note: CostOf(ContextCost.Of([call]))));
                list.Children.Add(details);
            }
            body = list;
        }
        StackPanel group = new() { Margin = new Thickness(0, 2, 0, 6) };
        group.Children.Add(Fold(Icons.Tool, Wording.CallsHeader(calls), StateOf(calls), body, code: calls.Count == 1, lead: calls.Count == 1 ? calls[0].Name : null, note: CostOf(ContextCost.Of(calls, reply))));
        group.Children.Add(body);
        panel.Children.Add(group);
        calls.Clear();
    }

    // A line that shows or hides what follows it on a press: an icon, a text on one line, a state, a chevron.
    // Another agent's message: one line as a tool call's, set apart by a chip in the accent that names who sent it,
    // and, unfolded, the message in Markdown behind a rule in the accent.
    private static StackPanel Agent(AgentMessage message)
    {
        Border details = new Border
        {
            Child = MarkdownView.Of(message.Text),
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(Look.Space3, 0, 0, 0),
        }.Paint(Border.BorderBrushProperty, Palette.Accent);
        Border chip = new Border
        {
            Child = new TextBlock { Text = Wording.AgentSender(message), FontSize = Look.CaptionSize, FontWeight = FontWeight.SemiBold }.Paint(TextBlock.ForegroundProperty, Palette.Accent),
            Padding = new Thickness(Look.Space2, 1, Look.Space2, 2),
            CornerRadius = new CornerRadius(Look.RadiusMedium),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Look.Space2, 0),
        }.Paint(Border.BorderBrushProperty, Palette.Accent);
        Button line = Fold(Icons.Message, Wording.AgentLine(message), null, details, tag: chip);
        StackPanel block = new() { Margin = new Thickness(0, Look.Space2, 0, 0) };
        block.Children.Add(line);
        block.Children.Add(details);
        return block;
    }

    // A note, such as what calls put in the context, goes on a second line under the text.
    private static Button Fold(string icon, string text, Control? state, Control details, bool code = false, Control? tag = null, string? lead = null, Control? note = null)
    {
        details.IsVisible = false;
        details.Margin = new Thickness(Look.Space4 + Look.Space2, 0, 0, Look.Space2);
        Grid line = new() { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        if (note is not null)
        {
            Grid.SetColumn(note, 2);
            Grid.SetRow(note, 1);
            line.Children.Add(note);
        }
        PathIcon glyph = Icons.Of(icon, 14);
        glyph.Margin = new Thickness(0, 0, Look.Space2 + 2, 0);
        line.Children.Add(glyph);
        if (tag is not null)
        {
            glyph.Paint(TemplatedControl.ForegroundProperty, Palette.Accent);
            Grid.SetColumn(tag, 1);
            line.Children.Add(tag);
        }
        TextBlock label = new() { Text = text, FontSize = Look.SmallSize, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        if (code)
        {
            label.FontFamily = Palette.CodeFont;
            label.FontSize = Look.CaptionSize;
        }
        if (lead is not null && ToolColors.KeyOf(lead) is string leadColor && text.StartsWith(lead, StringComparison.Ordinal))
        {
            label.Text = null;
            label.Inlines = [Colored(label, lead, leadColor), new Run(text[lead.Length..])];
        }
        Grid.SetColumn(label, 2);
        line.Children.Add(label);
        if (state is not null)
        {
            state.Margin = new Thickness(Look.Space2, 0, 0, 0);
            state.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(state, 3);
            line.Children.Add(state);
        }
        PathIcon chevron = Icons.Of(Icons.ChevronRight, 12);
        chevron.Margin = new Thickness(Look.Space2, 0, 0, 0);
        Grid.SetColumn(chevron, 4);
        line.Children.Add(chevron);
        Button button = new()
        {
            Content = line,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(Look.Space2, 6, Look.Space2, 6),
            Margin = new Thickness(-Look.Space2, 0, -Look.Space2, 0),
        };
        button.Classes.Add(Look.TextButton);
        button.Paint(TemplatedControl.ForegroundProperty, Palette.Secondary);
        button.Click += (_, _) =>
        {
            details.IsVisible = !details.IsVisible;
            chevron.Data = Geometry.Parse(details.IsVisible ? Icons.ChevronDown : Icons.ChevronRight);
        };
        return button;
    }

    // What calls put in the model's context, small under their line: dim grey, amber from 2 k tokens, red from 10 k,
    // so the call that swelled the context stands out. None before a result came back.
    private static TextBlock? CostOf(ContextCost? found)
    {
        if (found is not ContextCost cost)
        {
            return null;
        }
        string color = cost.Tokens >= 10_000 ? Palette.Critical : cost.Tokens >= 2_000 ? Palette.InlineCode : Palette.Tertiary;
        return new TextBlock { Text = Wording.CostLine(cost), FontSize = Look.CaptionSize - 1, Margin = new Thickness(0, 1, 0, 0) }
            .Paint(TextBlock.ForegroundProperty, color);
    }

    // The state of calls beside their line: « en cours » in the accent, a failure in red, a green check otherwise.
    private static Control StateOf(IReadOnlyList<ToolCall> calls)
    {
        string state = Wording.CallsState(calls);
        if (state.Length == 0)
        {
            return Icons.Of(Icons.Check, 12).Paint(TemplatedControl.ForegroundProperty, Palette.Success);
        }
        bool running = calls.Any(call => call.Result is null);
        return new TextBlock { Text = state, FontSize = Look.CaptionSize }.Paint(TextBlock.ForegroundProperty, running ? Palette.Accent : Palette.Critical);
    }

    private static StackPanel Call(ToolCall call)
    {
        StackPanel panel = new() { Margin = new Thickness(0, 2, 0, 6) };
        panel.Children.Add(Expandable(call.Name + "  ", Wording.Argument(call.Input), null));
        if (call.Result is { IsError: false, Patch: { Count: > 0 } patch })
        {
            panel.Children.Add(Diff(patch));
        }
        else if (call.Result is ToolResult result)
        {
            Control output = Expandable("", result.Text, result.IsError ? Palette.Critical : null);
            panel.Children.Add(new Border { Child = output, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(10, 6, 10, 6) }.Paint(Border.BackgroundProperty, Palette.Card));
        }
        else
        {
            panel.Children.Add(new TextBlock { Text = "en cours…", Margin = new Thickness(0, 4, 0, 0) }.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        }
        if (call.AgentId is string agentId)
        {
            panel.Children.Add(AgentLink.Button(agentId));
        }
        return panel;
    }

    // A text in the code font, cut past the cap so that a huge input or output does not weigh on the scrolling;
    // « Afficher tout » under a cut text puts the whole text in its place.
    private static Control Expandable(string prefix, string text, string? color)
    {
        SelectableTextBlock block = new()
        {
            Text = prefix + Wording.Cut(text, MaxOutputLength),
            FontFamily = Palette.CodeFont,
            FontSize = Palette.CodeSize,
            TextWrapping = TextWrapping.Wrap,
        };
        if (color is not null)
        {
            block.Paint(TextBlock.ForegroundProperty, color);
        }
        // Copied in full, even while the view shows it cut, and without the tool's name before it.
        block.ContextFlyout = Copying.Menu(block, "Copier tout", () => text);
        if (text.Length <= MaxOutputLength && text.Count(c => c == '\n') < 3)
        {
            return block;
        }
        StackPanel panel = new();
        panel.Children.Add(block);
        StackPanel actions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(-Look.Space2, Look.Space1, 0, 0) };
        Button copy = Copying.Button(() => text);
        actions.Children.Add(copy);
        if (text.Length > MaxOutputLength)
        {
            Button all = new() { Content = "Afficher tout", FontSize = Look.CaptionSize, VerticalAlignment = VerticalAlignment.Center };
            all.Classes.Add(Look.TextButton);
            all.Paint(TemplatedControl.ForegroundProperty, Palette.Accent);
            all.Click += (_, _) =>
            {
                block.Text = prefix + text;
                actions.Children.Remove(all);
            };
            actions.Children.Add(all);
        }
        panel.Children.Add(actions);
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
