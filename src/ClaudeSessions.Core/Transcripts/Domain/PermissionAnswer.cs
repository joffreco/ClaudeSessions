using System.Collections.Generic;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>The user's answer, from Conversations, to a dialog of Claude Code the hook offered.</summary>
/// <param name="PromptId">The id of the request answered.</param>
/// <param name="Allow">True to let the tool run (or to answer the questions), false to refuse it.</param>
/// <param name="Message">Why it is refused, or what to change in a plan, told to Claude; null when none.</param>
/// <param name="Answers">The answer to each question of an <c>AskUserQuestion</c>, by question: a choice, several joined by « , », or free text.</param>
/// <param name="Remember">True to stop asking for such a call, as Claude Code suggested.</param>
public sealed record PermissionAnswer(
    string PromptId,
    bool Allow,
    string? Message = null,
    IReadOnlyDictionary<string, string>? Answers = null,
    bool Remember = false);
