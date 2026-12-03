using System;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>A turn under way: Claude is working on the last prompt.</summary>
/// <param name="Started">When the prompt was sent; null when the transcript part read does not reach it.</param>
/// <param name="OutputTokens">Tokens the model wrote since the prompt, as far as the transcript tells.</param>
/// <param name="RunningTool">Name of the tool whose result is awaited; null between two calls.</param>
public sealed record TurnProgress(DateTimeOffset? Started, int OutputTokens, string? RunningTool)
{
    /// <summary>
    /// True when the tool awaited waits for the user in the terminal: a question of Claude (<c>AskUserQuestion</c>) or
    /// a plan to approve (<c>ExitPlanMode</c>). A message typed meanwhile lands in that dialog and is lost.
    /// </summary>
    public bool AwaitsAnswer => RunningTool is "AskUserQuestion" or "ExitPlanMode";
}
