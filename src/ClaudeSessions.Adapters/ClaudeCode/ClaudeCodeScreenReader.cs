using System;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Adapters.ClaudeCode;

/// <summary>Reads the screen of Claude Code: its field, its suggestion, its plan dialog and its <c>/rewind</c> menu.</summary>
public sealed class ClaudeCodeScreenReader : ISessionScreenReader, IRewindMenuReader
{
    /// <summary>The one reader, which keeps no state.</summary>
    public static readonly ClaudeCodeScreenReader Instance = new();

    private ClaudeCodeScreenReader()
    {
    }

    /// <inheritdoc />
    public IRewindMenuReader? RewindMenu => this;

    /// <inheritdoc />
    public string OpenCommand => "/rewind\r";

    /// <inheritdoc />
    public string? PromptField(TerminalScreen screen)
    {
        return ClaudePromptField.Read(screen);
    }

    /// <inheritdoc />
    public string? PromptSuggestion(TerminalScreen screen)
    {
        return ClaudePromptField.Suggestion(screen);
    }

    /// <inheritdoc />
    public char? PlanApprovalKey(string output, bool autoMode)
    {
        string visible = RewindMenuText.Visible(output);
        int shown = visible.LastIndexOf(RewindMenuText.PlanShown, StringComparison.Ordinal);
        return shown < 0 ? null : RewindMenuText.PlanApprovalKey(visible[shown..], autoMode);
    }

    /// <inheritdoc />
    public bool ListShown(string output)
    {
        return RewindMenuText.Visible(output).Contains(RewindMenuText.ListShown, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public bool ChoicesShown(string output)
    {
        return RewindMenuText.Visible(output).Contains(RewindMenuText.ChoicesShown, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public bool PointsAt(string output, string prompt)
    {
        return RewindMenuText.Visible(output).Contains(RewindMenuText.MessageKey(prompt), StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public char? ChoiceKey(string output, RewindMode mode)
    {
        return RewindMenuText.ChoiceKey(RewindMenuText.Visible(output), mode);
    }
}
