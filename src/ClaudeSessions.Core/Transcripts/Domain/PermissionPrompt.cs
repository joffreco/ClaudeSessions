using System.Collections.Generic;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>
/// A dialog of Claude Code waiting for the user, offered to Conversations by the hook: a question of Claude
/// (<c>AskUserQuestion</c>), a plan to approve (<c>ExitPlanMode</c>) or the permission to run a tool.
/// </summary>
/// <param name="Id">The request's id, which the answer must repeat.</param>
/// <param name="ToolName">The tool waiting: <c>AskUserQuestion</c>, <c>ExitPlanMode</c>, <c>Bash</c>, <c>Edit</c>…</param>
/// <param name="Questions">The questions of an <c>AskUserQuestion</c>; empty otherwise.</param>
/// <param name="Plan">The plan of an <c>ExitPlanMode</c>, in Markdown; null otherwise.</param>
/// <param name="Summary">What the tool would do, such as a Bash command or a file path; empty for a question or a plan.</param>
/// <param name="Details">More about it, such as the description Claude gave a Bash command; empty when none.</param>
/// <param name="CanRemember">True when Claude Code offers to stop asking for such a call (« ne plus demander »).</param>
public sealed record PermissionPrompt(
    string Id,
    string ToolName,
    IReadOnlyList<PromptQuestion> Questions,
    string? Plan,
    string Summary,
    string Details,
    bool CanRemember)
{
    /// <summary>The tool of a question of Claude.</summary>
    public const string QuestionTool = "AskUserQuestion";

    /// <summary>The tool of a plan to approve.</summary>
    public const string PlanTool = "ExitPlanMode";

    /// <summary>True for a question of Claude.</summary>
    public bool IsQuestion => ToolName == QuestionTool;

    /// <summary>True for a plan to approve.</summary>
    public bool IsPlan => ToolName == PlanTool;
}

/// <summary>A question the tab's program asks the user, with its choices.</summary>
/// <param name="Question">The question.</param>
/// <param name="Header">Its short label.</param>
/// <param name="Options">The choices offered.</param>
/// <param name="MultiSelect">True when several choices may be ticked.</param>
public sealed record PromptQuestion(string Question, string Header, IReadOnlyList<QuestionOption> Options, bool MultiSelect);

/// <summary>A choice of a question.</summary>
/// <param name="Label">The choice.</param>
/// <param name="Description">What it means; empty when none.</param>
public sealed record QuestionOption(string Label, string Description);
