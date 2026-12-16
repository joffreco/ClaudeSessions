using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>What the views say and decide about a conversation, without drawing it.</summary>
internal static class Wording
{
    /// <summary>Most recent entries drawn; older ones stay in the session's terminal.</summary>
    public const int MaxEntries = 300;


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
            AgentMessage message => message.Sender + "|" + message.Text.Length,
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
                case UserPrompt or AgentMessage or SlashCommand or ShellCommand or CompactionMarker:
                    return true;
            }
        }
        return true;
    }

    /// <summary>
    /// The question a final response answers, to recall it above the answer: the last message of the user before it,
    /// within the same turn. None when the response follows that message directly and starts with its answer, since
    /// the bubble is then in sight.
    /// </summary>
    /// <param name="entries">The conversation.</param>
    /// <param name="index">The position of the final response.</param>
    /// <returns>The question, or null.</returns>
    public static UserPrompt? QuestionOf(IReadOnlyList<ConversationEntry> entries, int index)
    {
        for (int previous = index - 1; previous >= 0; previous--)
        {
            switch (entries[previous])
            {
                case UserPrompt prompt:
                    bool direct = previous == index - 1 && entries[index] is AssistantMessage reply && reply.Blocks.All(block => block is AssistantText);
                    return direct ? null : prompt;
                case AgentMessage or SlashCommand or ShellCommand or CompactionMarker:
                    return null;
            }
        }
        return null;
    }

    /// <summary>The argument that says the most about a call, whole: the command of Bash, the file of Edit.</summary>
    /// <param name="input">The call's arguments, as JSON.</param>
    /// <returns>The argument, or the JSON when none is known.</returns>
    public static string Argument(string input)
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
                        return value.GetString() ?? "";
                    }
                }
            }
        }
        catch (JsonException)
        {
        }
        return input;
    }

    /// <summary>
    /// The line folding consecutive tool calls, their state drawn apart: « 3 outils · Bash, Read », or for one call
    /// its name and the first line of its argument, « Bash · git status ».
    /// </summary>
    /// <param name="calls">The calls.</param>
    /// <returns>The line.</returns>
    public static string CallsHeader(IReadOnlyList<ToolCall> calls)
    {
        return calls.Count == 1
            ? CallLine(calls[0])
            : $"{calls.Count} outils · " + string.Join(", ", calls.Select(call => call.Name).Distinct());
    }

    /// <summary>One tool call on a line: its name and the first line of its argument.</summary>
    /// <param name="call">The call.</param>
    /// <returns>The line.</returns>
    public static string CallLine(ToolCall call)
    {
        string argument = Argument(call.Input).Trim();
        int end = argument.IndexOf('\n', StringComparison.Ordinal);
        string first = end < 0 ? argument : argument[..end];
        return first.Length == 0 ? call.Name : $"{call.Name} · {Cut(first, 200)}";
    }

    /// <summary>Another agent's message on a line: its first line of text, without Markdown marks.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The line.</returns>
    public static string AgentLine(AgentMessage message)
    {
        string first = message.Text.Split('\n').Select(line => line.Trim().TrimStart('#', '>', '-', '*', ' ').Replace("**", "", StringComparison.Ordinal)).FirstOrDefault(line => line.Length > 0) ?? "";
        return Cut(first, 200);
    }

    /// <summary>Who sent another agent's message, as its chip says it.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The sender.</returns>
    public static string AgentSender(AgentMessage message) => message.Sender.Length == 0 ? "Sous-agent" : message.Sender;

    /// <summary>
    /// What calls put in the model's context, under their line: « 32 l. · 1 053 jetons » when the transcript told it,
    /// « 32 l. · ≈ 350 jetons » or « image · ≈ 1,5 k jetons » when estimated.
    /// </summary>
    /// <param name="cost">The calls' cost.</param>
    /// <returns>The line.</returns>
    public static string CostLine(ContextCost cost)
    {
        List<string> parts = [];
        if (cost.Lines > 0 || cost.Images == 0)
        {
            parts.Add(cost.Lines.ToString("N0", French) + " l.");
        }
        if (cost.Images > 0)
        {
            parts.Add(cost.Images == 1 ? "image" : cost.Images.ToString(French) + " images");
        }
        if (cost.Exact)
        {
            parts.Add(cost.Tokens.ToString("N0", French) + " jetons");
        }
        else
        {
            // An estimate shows no more digits than it is worth: tens below a thousand, then tenths of a thousand.
            double thousands = cost.Tokens / 1000.0;
            parts.Add("≈ " + (cost.Tokens < 1000
                ? Math.Max(10, (int)Math.Round(cost.Tokens / 10.0) * 10).ToString(French)
                : thousands.ToString(thousands < 10 ? "0.0" : "N0", French) + " k") + " jetons");
        }
        return string.Join(" · ", parts);
    }

    /// <summary>The state of consecutive tool calls, beside their line: « en cours », « 1 en échec », or none.</summary>
    /// <param name="calls">The calls.</param>
    /// <returns>The state; empty when all succeeded.</returns>
    public static string CallsState(IReadOnlyList<ToolCall> calls)
    {
        int failed = calls.Count(call => call.Result?.IsError == true);
        return calls.Any(call => call.Result is null) ? "en cours"
            : failed == 0 ? ""
            : calls.Count == 1 ? "échec"
            : $"{failed} en échec";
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

    /// <summary>Describes a compaction under way, such as « Compaction de la conversation · 33 s ».</summary>
    /// <param name="compaction">The compaction.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The line.</returns>
    public static string Activity(CompactionSignal compaction, DateTimeOffset now)
    {
        return (compaction.Automatic ? "Compaction automatique" : "Compaction de la conversation") + " · " + Duration(CompactionActivity.Elapsed(compaction, now));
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

    /// <summary>Why a message is kept while the transcript shows a question or a plan waiting for the user.</summary>
    public const string QuestionWaits = "Claude attend ta réponse à une question : réponds-y (carte ci-dessus ou bouton Terminal), puis renvoie le message. Rien n'a été envoyé.";

    /// <summary>What became of a copy.</summary>
    /// <param name="copied">Whether the clipboard took the text.</param>
    /// <returns>A word or a sentence.</returns>
    public static string Copied(bool copied)
    {
        return copied ? "Copié" : "Rien n'a été copié : le presse-papiers est occupé. Réessaie.";
    }

    /// <summary>What became of a message sent to a session.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>A sentence.</returns>
    public static string Sent(PromptOutcome outcome)
    {
        return outcome switch
        {
            PromptOutcome.Sent => $"Envoyé à {DateTime.Now.ToString("HH:mm", French)}.",
            PromptOutcome.SentToMenu => "Cette commande ouvre un menu de Claude Code : il s'affiche dans le panneau Terminal, où tu y réponds.",
            PromptOutcome.AwaitingApproval => "Claude attend ta réponse au dialogue ci-dessus : réponds-y, puis renvoie le message.",
            PromptOutcome.NotRunning => "La session de cet onglet ne tourne pas (onglet en veille, ou pas encore affiché depuis le démarrage) : réveille-la, puis renvoie le message.",
            PromptOutcome.Busy => "Claude travaille : attends la fin du tour.",
            PromptOutcome.FieldNotEmpty => "Le champ de saisie du terminal contient déjà du texte, que ton message aurait rejoint : rien n'a été envoyé. Vide-le (bouton Terminal), puis renvoie le message.",
            PromptOutcome.NotSubmitted => "Ton message a été tapé dans le terminal, mais il n'est pas parti : il est resté dans le champ de saisie. Regarde le bouton Terminal.",
            PromptOutcome.NoSuchTab => "Cet onglet n'est plus ouvert dans ClaudeSessions.",
            PromptOutcome.NoField => "Le champ de saisie de Claude n'apparaît pas dans le terminal : une question ou un menu attend sans doute ta réponse. Rien n'a été envoyé ; réponds-y (bouton Terminal), puis renvoie le message.",
            _ => "ClaudeSessions ne répond pas : vérifie qu'il est ouvert et à jour.",
        };
    }

    /// <summary>Where an update of the apps asked from here stands.</summary>
    /// <param name="status">Where it stands; null when ClaudeSessions does not answer.</param>
    /// <param name="target">What the update replaces.</param>
    /// <returns>A sentence.</returns>
    public static string Update(UpdateStatus? status, UpdateTarget target = UpdateTarget.ClaudeSessions)
    {
        return status?.State switch
        {
            UpdateState.Installing when target == UpdateTarget.Conversations => "Installation : Conversations redémarre sur le PC dans un instant ; ClaudeSessions et ses sessions continuent.",
            UpdateState.Checking => "Vérification des mises à jour sur le PC…",
            UpdateState.UpToDate => $"Les apps du PC sont à jour{(status.Head.Length >= 7 ? $" (commit {status.Head[..7]})" : "")}.",
            UpdateState.Available => "Une mise à jour attend ta réponse.",
            UpdateState.Building => "Compilation de la nouvelle version sur le PC… (une minute ou deux)",
            UpdateState.Installing => "Installation : ClaudeSessions redémarre avec ses sessions ; Conversations se reconnecte dans un instant.",
            UpdateState.Failed or UpdateState.NotFromRepo => "La mise à jour n'a pas abouti : " + Cut(status.Detail, 600),
            UpdateState.Idle => "Aucune mise à jour en cours.",
            _ => "ClaudeSessions ne répond pas : la mise à jour n'a pas pu être suivie.",
        };
    }

    /// <summary>What the user needs to say yes to an update of Conversations: the changes and the uncommitted files.</summary>
    /// <param name="changes">The subjects of the commits missing from the installed version.</param>
    /// <param name="uncommitted">How many files of the repository are changed and not committed.</param>
    /// <param name="head">The commit the update would install.</param>
    /// <param name="onPc">True when asked from another device, ClaudeSessions doing the update on the PC.</param>
    /// <returns>The text of the question.</returns>
    public static string UpdateQuestion(IReadOnlyList<string> changes, int uncommitted, string head, bool onPc)
    {
        System.Text.StringBuilder text = UpdateChanges(changes, uncommitted, head);
        text.Append(onPc
            ? "\nClaudeSessions compile la nouvelle version et remplace seulement Conversations sur le PC ; ClaudeSessions et ses sessions continuent."
            : "\nConversations se ferme pendant l'installation et revient ensuite ; ClaudeSessions et ses sessions continuent.");
        return text.ToString();
    }

    /// <summary>What the user needs to say yes to an update of ClaudeSessions: the changes and the sessions it interrupts.</summary>
    /// <param name="found">What the check found.</param>
    /// <returns>The text of the question.</returns>
    public static string ClaudeSessionsUpdateQuestion(UpdateStatus found)
    {
        System.Text.StringBuilder text = UpdateChanges(found.Changes, found.UncommittedFiles, found.Head);
        text.Append("\nClaudeSessions compile la nouvelle version, se ferme pendant l'installation et revient avec ses sessions ; Conversations se reconnecte ensuite.");
        if (found.BusySessions.Count > 0)
        {
            text.Append("\n\nCes sessions travaillent et seront interrompues : ").Append(string.Join(", ", found.BusySessions)).Append('.');
        }
        return text.ToString();
    }

    private static System.Text.StringBuilder UpdateChanges(IReadOnlyList<string> changes, int uncommitted, string head)
    {
        System.Text.StringBuilder text = new();
        text.Append(changes.Count > 0 ? "Nouveautés :\n" : $"Une autre version est disponible{(head.Length >= 7 ? $" (commit {head[..7]})" : "")}.\n");
        foreach (string change in changes.Take(15))
        {
            text.Append("• ").Append(change).Append('\n');
        }
        if (changes.Count > 15)
        {
            text.Append(French, $"… et {changes.Count - 15} autres\n");
        }
        if (uncommitted > 0)
        {
            text.Append(French, $"\nLe dépôt a {uncommitted} fichier(s) modifié(s) non commité(s) : la mise à jour les installe aussi.\n");
        }
        return text;
    }

    /// <summary>The button and tip that open a subagent's conversation.</summary>
    public const string OpenAgent = "Voir l'agent";

    /// <summary>What the empty field shows when Claude Code suggests nothing.</summary>
    public const string WriteToSession = "Écrire à la session";

    /// <summary>Says why the ✦ menu lists no model.</summary>
    /// <param name="unreachable">True when ClaudeSessions or the server gave no list, false when the list was empty.</param>
    /// <returns>The sentence.</returns>
    public static string NoModels(bool unreachable)
    {
        return unreachable
            ? "La liste des modèles n'est pas venue : vérifie qu'Ollama tourne et que ClaudeSessions est à jour."
            : "Aucun modèle du serveur ne sait appeler des outils.";
    }

    /// <summary>The line under a model in the phone's list: what it is, and whether the tab runs it.</summary>
    /// <param name="model">The model.</param>
    /// <returns>The line.</returns>
    public static string ModelDetail(ModelChoice model)
    {
        string detail = model.Detail.Length > 0 ? model.Detail : model.Name;
        return model.Current ? detail + " · actuel" : detail;
    }

    /// <summary>The title of the question asked before /clear.</summary>
    public const string ClearTitle = "Effacer la conversation ?";

    /// <summary>What /clear does, asked before it is sent.</summary>
    public const string ClearQuestion = "La session repart d'une conversation vide : Claude oublie tout ce qui précède. L'ancienne conversation reste sur le disque et se reprend avec /resume. Ton brouillon reste dans le champ.";

    /// <summary>The yes of the question asked before /clear.</summary>
    public const string ClearYes = "Effacer";

    /// <summary>The button that puts in the field the prompt Claude Code suggests, as Tab does.</summary>
    public const string TakeSuggestion = "Prendre la suggestion";

    /// <summary>The tip of the button that leaves a subagent's conversation.</summary>
    public const string BackToConversation = "Revenir à la conversation";

    /// <summary>Says that a subagent's conversation cannot be read.</summary>
    public const string AgentUnreadable = "La conversation de cet agent ne peut pas être lue pour l'instant.";

    /// <summary>A subagent's row, as the CLI lists it, such as « general-purpose  Answer review A  27 s · ↓ 74,2 k jetons ».</summary>
    /// <param name="run">The agent.</param>
    /// <returns>The row's text.</returns>
    public static string AgentRow(AgentRun run)
    {
        List<string> facts = [];
        if (run.Elapsed is TimeSpan elapsed)
        {
            facts.Add(Duration(elapsed));
        }
        if (run.OutputTokens > 0)
        {
            facts.Add("↓ " + (run.OutputTokens < 1000
                ? string.Create(French, $"{run.OutputTokens} jetons")
                : string.Create(French, $"{run.OutputTokens / 1000.0:0.#} k jetons")));
        }
        if (run.State == AgentRunState.Stopped)
        {
            facts.Add("arrêté");
        }
        string name = string.Join("  ", new[] { run.AgentType, run.Description }.Where(part => part.Length > 0));
        return string.Join("   ", new[] { name.Length > 0 ? name : run.AgentId, string.Join(" · ", facts) }.Where(part => part.Length > 0));
    }

    /// <summary>The line that folds the last turn's agents while none runs.</summary>
    /// <param name="count">How many agents.</param>
    /// <param name="unfolded">True while they are shown.</param>
    /// <returns>The line, such as « ▸ 3 agents ».</returns>
    public static string AgentsFolded(int count, bool unfolded)
    {
        return (unfolded ? "▾ " : "▸ ") + (count == 1 ? "1 agent" : string.Create(French, $"{count} agents"));
    }

    /// <summary>The header of a subagent's conversation: the tab, then the agent's kind and what it does.</summary>
    /// <param name="tabTitle">The tab's title.</param>
    /// <param name="meta">The agent's meta; null when not read.</param>
    /// <param name="agentId">The agent's id, shown when nothing else names it.</param>
    /// <returns>The header.</returns>
    public static string AgentHeader(string tabTitle, AgentMeta? meta, string agentId)
    {
        return string.Join(" · ", new[] { tabTitle, meta?.AgentType ?? "", meta?.Description is { Length: > 0 } description ? description : (meta is null ? agentId : "") }.Where(part => part.Length > 0));
    }

    /// <summary>The word under a message waiting in Claude Code's queue.</summary>
    public const string Queued = "En attente · part à la fin du tour";

    /// <summary>Says that a message sent never showed up in the conversation.</summary>
    /// <param name="text">The message.</param>
    /// <returns>A sentence.</returns>
    public static string NotArrived(string text)
    {
        string start = text.Trim().ReplaceLineEndings(" ");
        return $"« {(start.Length > 40 ? start[..40] + "…" : start)} » n'apparaît pas dans la conversation : il est peut-être resté dans le champ du terminal. Regarde le bouton Terminal avant de le renvoyer.";
    }

    /// <summary>What became of Escape, sent to stop Claude.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>A sentence.</returns>
    public static string Stopped(PromptOutcome outcome)
    {
        return outcome switch
        {
            PromptOutcome.Sent => "Claude est interrompu, comme avec Échap dans le terminal.",
            PromptOutcome.NotRunning => "La session de cet onglet ne tourne pas : rien à interrompre.",
            PromptOutcome.NoSuchTab => "Cet onglet n'est plus ouvert dans ClaudeSessions.",
            _ => "ClaudeSessions ne répond pas : vérifie qu'il est ouvert et à jour.",
        };
    }

    /// <summary>What became of a rewind.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <param name="mode">What was to be restored.</param>
    /// <returns>A sentence.</returns>
    public static string Rewound(RewindOutcome outcome, RewindMode mode)
    {
        return outcome switch
        {
            RewindOutcome.Done when mode == RewindMode.Code => "Les fichiers sont revenus à leur état d'avant ce message ; la conversation n'a pas changé.",
            RewindOutcome.Done => (mode == RewindMode.CodeAndConversation ? "La conversation et les fichiers sont revenus" : "La conversation est revenue")
                + " à avant ce message, qui est de nouveau dans le champ. Ton prochain message partira de là.",
            RewindOutcome.NoSuchTab => "Cet onglet n'est plus ouvert dans ClaudeSessions.",
            RewindOutcome.NotRunning => "La session de cet onglet ne tourne pas : réveille-la d'abord.",
            RewindOutcome.AwaitingApproval => "Claude attend ta réponse au dialogue ci-dessus : réponds-y d'abord.",
            RewindOutcome.MenuNotFound => "Le menu /rewind de Claude Code ne s'est pas affiché comme prévu, et rien n'a été restauré.",
            RewindOutcome.MessageMismatch => "Le menu /rewind ne pointait pas sur ce message : il a été refermé sans rien restaurer.",
            RewindOutcome.OptionUnavailable => "Claude Code n'offre pas cette restauration pour ce message, parce qu'aucun fichier n'a changé depuis. Rien n'a été restauré.",
            RewindOutcome.NotSupported => "Le programme de cet onglet ne sait pas revenir à un message précédent. Rien n'a été restauré.",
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
