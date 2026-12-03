using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>What the views say and decide about a conversation, without drawing it.</summary>
internal static class Wording
{
    /// <summary>Most recent entries drawn; older ones stay in the session's terminal.</summary>
    public const int MaxEntries = 300;

    private const int MaxSummaryLength = 160;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-CA");
    private static readonly string[] SummaryKeys = ["command", "file_path", "path", "pattern", "url", "query", "description", "prompt"];

    /// <summary>
    /// Tells whether an entry would draw the same as when its signature was taken: only the entries whose
    /// signature changed are drawn again, which keeps the scroll position and what the user unfolded.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="final">True when the entry is the final response of its turn.</param>
    /// <returns>Its signature.</returns>
    public static string Signature(ConversationEntry entry, bool final)
    {
        string content = entry switch
        {
            UserPrompt prompt => prompt.Text,
            AssistantMessage reply => string.Join("|", reply.Blocks.Select(block => block switch
            {
                AssistantText text => "t" + text.Text.Length,
                AssistantThinking thinking => "r" + thinking.Text.Length,
                ToolCall call => "c" + call.Id + (call.Result is null ? "" : "+"),
                _ => "?",
            })),
            SlashCommand command => command.Name + " " + command.Arguments,
            ShellCommand shell => shell.Command,
            CommandOutput output => output.Text.Length.ToString(CultureInfo.InvariantCulture),
            Notice notice => notice.Text,
            TurnEnd end => end.Interrupted + "|" + end.Duration?.Ticks,
            _ => "",
        };
        return $"{entry.GetType().Name}|{entry.Timestamp?.UtcTicks}|{(final ? "F" : "")}|{content}";
    }

    /// <summary>
    /// Tells whether an entry is the final response of its turn: a reply that ends with text, after its last
    /// tool call, and that no other reply follows. While the session works, its last reply counts as final.
    /// </summary>
    /// <param name="entries">The conversation's entries.</param>
    /// <param name="index">The entry's position.</param>
    /// <returns>True for a final response.</returns>
    public static bool IsFinal(IReadOnlyList<ConversationEntry> entries, int index)
    {
        if (entries[index] is not AssistantMessage { Blocks: [.., AssistantText] })
        {
            return false;
        }
        for (int next = index + 1; next < entries.Count; next++)
        {
            switch (entries[next])
            {
                case AssistantMessage:
                    return false;
                case UserPrompt or SlashCommand or ShellCommand or CompactionMarker:
                    return true;
            }
        }
        return true;
    }

    /// <summary>The argument that says the most about a call, such as the command of Bash or the file of Edit.</summary>
    /// <param name="input">The call's arguments, as JSON.</param>
    /// <returns>One line.</returns>
    public static string Summary(string input)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(input);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (string key in SummaryKeys)
                {
                    if (document.RootElement.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.String)
                    {
                        return Cut(value.GetString() ?? "", MaxSummaryLength);
                    }
                }
            }
        }
        catch (JsonException)
        {
        }
        return Cut(input, MaxSummaryLength);
    }

    /// <summary>The line folding consecutive tool calls, such as « 3 outils : Bash, Read · en cours ».</summary>
    /// <param name="calls">The calls.</param>
    /// <returns>The line.</returns>
    public static string CallsHeader(IReadOnlyList<ToolCall> calls)
    {
        int running = calls.Count(call => call.Result is null);
        int failed = calls.Count(call => call.Result?.IsError == true);
        return (calls.Count == 1 ? "1 outil" : $"{calls.Count} outils")
            + " : " + string.Join(", ", calls.Select(call => call.Name).Distinct())
            + (running > 0 ? " · en cours" : "")
            + (failed > 0 ? $" · {failed} en échec" : "");
    }

    /// <summary>Shortens a text to a length, with an ellipsis.</summary>
    /// <param name="text">The text.</param>
    /// <param name="length">Its longest length.</param>
    /// <returns>The text, shortened when longer.</returns>
    public static string Cut(string text, int length)
    {
        return text.Length <= length ? text : string.Concat(text.AsSpan(0, length), "…");
    }

    /// <summary>When an entry was written: the hour today, the day and hour before.</summary>
    /// <param name="timestamp">The time, or null.</param>
    /// <returns>The time, written; empty when unknown.</returns>
    public static string Time(DateTimeOffset? timestamp)
    {
        if (timestamp is not DateTimeOffset moment)
        {
            return "";
        }
        DateTime local = moment.LocalDateTime;
        return local.Date == DateTime.Today ? local.ToString("HH:mm", French) : local.ToString("d MMM HH:mm", French);
    }

    /// <summary>Describes a turn under way, such as « Claude travaille · 33 s · ↓ 2,5 k jetons · Bash en cours ».</summary>
    /// <param name="progress">The turn.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The line.</returns>
    public static string Activity(TurnProgress progress, DateTimeOffset now)
    {
        List<string> parts = ["Claude travaille"];
        if (progress.Started is DateTimeOffset started)
        {
            parts.Add(Duration(now - started));
        }
        if (progress.OutputTokens > 0)
        {
            parts.Add("↓ " + (progress.OutputTokens < 1000
                ? string.Create(French, $"{progress.OutputTokens} jetons")
                : string.Create(French, $"{progress.OutputTokens / 1000.0:0.#} k jetons")));
        }
        if (progress.RunningTool is string tool)
        {
            parts.Add(tool + " en cours");
        }
        return string.Join(" · ", parts);
    }

    /// <summary>Writes a duration the way the terminal does: « 33 s », « 1 min 12 s », « 1 h 05 min ».</summary>
    /// <param name="duration">The duration.</param>
    /// <returns>The duration, written.</returns>
    public static string Duration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }
        if (duration.TotalHours >= 1)
        {
            return string.Create(French, $"{(int)duration.TotalHours} h {duration.Minutes:00} min");
        }
        return duration.TotalMinutes >= 1
            ? string.Create(French, $"{duration.Minutes} min {duration.Seconds} s")
            : string.Create(French, $"{duration.Seconds} s");
    }

    /// <summary>What became of a message sent to a session.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>A sentence.</returns>
    public static string Sent(PromptOutcome outcome)
    {
        return outcome switch
        {
            PromptOutcome.Sent => $"Envoyé à {DateTime.Now.ToString("HH:mm", French)}.",
            PromptOutcome.SentToMenu => "Cette commande ouvre un menu : il s'affiche dans ClaudeSessions, sur le PC.",
            PromptOutcome.AwaitingApproval => "La session attend une autorisation : réponds d'abord dans ClaudeSessions, puis renvoie le message.",
            PromptOutcome.NotRunning => "La session de cet onglet ne tourne pas (onglet en veille, ou pas encore affiché depuis le démarrage) : réveille-la, puis renvoie le message.",
            PromptOutcome.NoSuchTab => "Cet onglet n'est plus ouvert dans ClaudeSessions.",
            _ => "ClaudeSessions ne répond pas : vérifie qu'il est ouvert et à jour.",
        };
    }

    /// <summary>What became of a command about the windows.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>A sentence; empty when done.</returns>
    public static string Window(WindowOutcome outcome)
    {
        return outcome switch
        {
            WindowOutcome.Done => "",
            WindowOutcome.NoSuchWindow => "Cette fenêtre n'est plus ouverte dans ClaudeSessions.",
            _ => "ClaudeSessions ne répond pas : vérifie qu'il est ouvert et à jour.",
        };
    }

    /// <summary>The last folder of a WSL path.</summary>
    /// <param name="cwd">The path.</param>
    /// <returns>Its name.</returns>
    public static string FolderName(string cwd)
    {
        string trimmed = cwd.TrimEnd('/');
        int slash = trimmed.LastIndexOf('/');
        return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
    }
}
