using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClaudeSessions.Adapters.Bench;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// ollama-local's bench of second opinions, drawn over the view and read again every half minute, on a phone as on a
/// computer: the question a model is answering, then one row per model with its note for each question, and under
/// it the detail of the answer touched, its figures, its note and its text.
/// </summary>
internal static class BenchPanel
{
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(30);
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-CA");

    /// <summary>Shows the panel until it is closed.</summary>
    /// <param name="host">The grid the panel is drawn over, whole.</param>
    /// <param name="source">Where the bench is read.</param>
    /// <returns>When the panel is closed.</returns>
    public static Task ShowAsync(Grid host, BenchSource source)
    {
        TaskCompletionSource closed = new();
        DispatcherTimer timer = new() { Interval = Period };
        Border overlay = new();
        TextBlock running = Secondary("");
        Grid table = new();
        StackPanel detail = new() { Margin = new Thickness(0, Look.Space4, 0, 0) };
        TextBlock status = Secondary("");
        BenchState? state = null;
        (string Model, string Question)? chosen = null;
        bool reading = false;

        void ShowDetail()
        {
            detail.Children.Clear();
            BenchAnswer? answer = chosen is var (model, question) && state is not null
                ? state.Answers.LastOrDefault(item => item.Model == model && item.Question == question)
                : null;
            if (answer is null)
            {
                detail.Children.Add(Secondary("Touche une case pour voir la réponse."));
                return;
            }
            detail.Children.Add(new TextBlock { Text = answer.Model + " · " + answer.Question, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            detail.Children.Add(Secondary(Figures(answer)));
            if (answer.Note is BenchNote note)
            {
                detail.Children.Add(Line("Note : " + note.Score.ToString(French) + (note.OrderOk is bool order ? (order ? ", ordre respecté" : ", ordre non respecté") : "")));
                detail.Children.Add(Line("Trouvées : " + (note.Found.Count > 0 ? string.Join(", ", note.Found) : "aucune")));
                if (note.FalseAlarms.Count > 0)
                {
                    detail.Children.Add(Line("Fausses alertes : " + string.Join(" ; ", note.FalseAlarms)));
                }
                if (note.Neutral.Count > 0)
                {
                    detail.Children.Add(Line("Neutres : " + string.Join(" ; ", note.Neutral)));
                }
                if (note.Comment.Length > 0)
                {
                    detail.Children.Add(Line(note.Comment));
                }
            }
            else
            {
                detail.Children.Add(Secondary(answer.Error is null ? "Pas encore notée." : "Échec : " + answer.Error));
            }
            if (answer.Answer is string text)
            {
                SelectableTextBlock body = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, Look.Space2, 0, 0) };
                body.Paint(TextBlock.ForegroundProperty, Palette.Text);
                detail.Children.Add(new Border { Child = body, Padding = new Thickness(8), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, Look.Space2, 0, 0) }.Paint(Border.BackgroundProperty, Palette.Background));
            }
        }

        void ShowTable()
        {
            table.Children.Clear();
            table.RowDefinitions.Clear();
            table.ColumnDefinitions.Clear();
            if (state is null)
            {
                return;
            }
            running.Text = state.Running is BenchRunning underWay
                ? "En cours : " + underWay.Model + " · " + underWay.Question + ", depuis " + Minutes(DateTimeOffset.Now - underWay.Started)
                : "Aucune question en cours.";
            List<string> questions = [.. state.Answers.Select(answer => answer.Question).Distinct()];
            List<string> models = [.. state.Answers.Select(answer => answer.Model).Distinct()];
            if (state.Running is BenchRunning current)
            {
                if (!questions.Contains(current.Question))
                {
                    questions.Add(current.Question);
                }
                if (!models.Contains(current.Model))
                {
                    models.Add(current.Model);
                }
            }
            if (models.Count == 0)
            {
                running.Text += " Aucune réponse enregistrée.";
                return;
            }
            table.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            foreach (string _ in questions)
            {
                table.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(44)));
            }
            table.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(52)));
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int column = 0; column < questions.Count; column++)
            {
                Place(table, Header("Q" + (column + 1).ToString(French)), 0, column + 1);
            }
            Place(table, Header("Total"), 0, questions.Count + 1);
            for (int row = 0; row < models.Count; row++)
            {
                string model = models[row];
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Place(table, new TextBlock { Text = model, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, row + 1, 0);
                int total = 0;
                bool anyNote = false;
                for (int column = 0; column < questions.Count; column++)
                {
                    string question = questions[column];
                    BenchAnswer? answer = state.Answers.LastOrDefault(item => item.Model == model && item.Question == question);
                    bool now = state.Running is BenchRunning on && on.Model == model && on.Question == question;
                    string mark = answer?.Note is BenchNote note ? note.Score.ToString(French) : answer is null ? (now ? "…" : "") : answer.Error is null ? "·" : "×";
                    if (answer?.Note is BenchNote counted)
                    {
                        total += counted.Score;
                        anyNote = true;
                    }
                    Button cell = new() { Content = mark, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(2), Padding = new Thickness(0, 4), IsEnabled = answer is not null };
                    cell.Click += (_, _) =>
                    {
                        chosen = (model, question);
                        ShowDetail();
                    };
                    Place(table, cell, row + 1, column + 1);
                }
                Place(table, new TextBlock { Text = anyNote ? total.ToString(French) : "", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold }, row + 1, questions.Count + 1);
            }
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            TextBlock legend = Secondary(string.Join(" · ", questions.Select((question, index) => "Q" + (index + 1).ToString(French) + " " + question))
                + ". Un chiffre est la note, · une réponse pas encore notée, × un échec, … la question en cours.");
            legend.Margin = new Thickness(0, Look.Space2, 0, 0);
            Place(table, legend, models.Count + 1, 0);
            Grid.SetColumnSpan(legend, questions.Count + 2);
        }

        async Task RefreshAsync()
        {
            if (reading)
            {
                return;
            }
            reading = true;
            try
            {
                state = await Task.Run(source.Read).ConfigureAwait(true);
                status.Text = "Lu à " + DateTimeOffset.Now.ToString("HH:mm", French) + ".";
                ShowTable();
                ShowDetail();
            }
            catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException)
            {
                status.Text = "Le banc ne peut pas être lu : " + exception.Message;
            }
            finally
            {
                reading = false;
            }
        }

        void Close()
        {
            timer.Stop();
            host.Children.Remove(overlay);
            closed.TrySetResult();
        }

        Button close = new() { Content = "Fermer" };
        close.Click += (_, _) => Close();
        Grid header = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(new TextBlock { Text = "Banc d'avis", FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        StackPanel body = new();
        body.Children.Add(running);
        body.Children.Add(new Border { Child = table, Margin = new Thickness(0, Look.Space3, 0, 0) });
        body.Children.Add(detail);
        DockPanel content = new();
        DockPanel.SetDock(header, Dock.Top);
        content.Children.Add(header);
        DockPanel.SetDock(status, Dock.Bottom);
        content.Children.Add(status);
        content.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        overlay.Child = content;
        overlay.Padding = new Thickness(12);
        overlay.Paint(Border.BackgroundProperty, Palette.Card);
        Grid.SetColumnSpan(overlay, Math.Max(1, host.ColumnDefinitions.Count));
        Grid.SetRowSpan(overlay, Math.Max(1, host.RowDefinitions.Count));
        host.Children.Add(overlay);
        timer.Tick += async (_, _) => await RefreshAsync().ConfigureAwait(true);
        timer.Start();
        ShowDetail();
        _ = RefreshAsync();
        return closed.Task;
    }

    private static string Figures(BenchAnswer answer)
    {
        List<string> parts = [];
        if (answer.Date is DateTimeOffset date)
        {
            parts.Add(date.ToLocalTime().ToString("d MMM HH:mm", French));
        }
        if (answer.Seconds is double seconds)
        {
            parts.Add(Minutes(TimeSpan.FromSeconds(seconds)));
        }
        if (answer.LoadSeconds is double load && load > 0)
        {
            parts.Add("chargement " + load.ToString("0", French) + " s");
        }
        if (answer.PromptTps is double read)
        {
            parts.Add("lecture " + read.ToString("0.#", French) + " j/s");
        }
        if (answer.AnswerTps is double written)
        {
            parts.Add("écriture " + written.ToString("0.##", French) + " j/s");
        }
        if (answer.AnswerTokens is int tokens)
        {
            parts.Add(tokens.ToString("N0", French) + " jetons écrits");
        }
        return string.Join(" · ", parts);
    }

    private static string Minutes(TimeSpan span)
    {
        return span.TotalMinutes < 1 ? ((int)span.TotalSeconds).ToString(French) + " s" : ((int)span.TotalMinutes).ToString(French) + " min " + span.Seconds.ToString("00", French) + " s";
    }

    private static TextBlock Header(string text)
    {
        TextBlock block = Secondary(text);
        block.HorizontalAlignment = HorizontalAlignment.Center;
        return block;
    }

    private static TextBlock Secondary(string text)
    {
        TextBlock block = new() { Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        block.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
        return block;
    }

    private static SelectableTextBlock Line(string text)
    {
        SelectableTextBlock block = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        block.Paint(TextBlock.ForegroundProperty, Palette.Text);
        return block;
    }

    private static void Place(Grid grid, Control control, int row, int column)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }
}
