namespace ClaudeSessions.Core.Domain;

/// <summary>
/// The state of a tab as ClaudeSessions paints it, published so that every Conversations shows the same:
/// the mark in front of its title, what it expects from the user, how full its context is, and the prompt Claude Code
/// suggests in its empty field.
/// </summary>
/// <param name="Mark">The mark: nothing, the green ✳ or a spinner.</param>
/// <param name="Attention">What it expects from the user.</param>
/// <param name="ContextPercent">The share of the context window its session uses, as its status line last said; null when unknown.</param>
/// <param name="Suggestion">The prompt Claude Code suggests, faint, in the empty field of a session that waits; null when none shows.</param>
public sealed record TabState(TabMark Mark, TabAttention Attention, int? ContextPercent = null, string? Suggestion = null)
{
    /// <summary>From this share of the context window on, Conversations marks the tab with an orange dot.</summary>
    public const int ContextWarningPercent = 60;

    /// <summary>A tab whose session does not run and that expects nothing.</summary>
    public static TabState Quiet { get; } = new(TabMark.None, TabAttention.None);

    /// <summary>The longest suggestion published, in characters; a longer one is cut on a character's boundary.</summary>
    public const int MaxSuggestionLength = 500;

    /// <summary>Gets a value indicating whether the context is full enough to be marked.</summary>
    public bool ContextFilling => ContextPercent >= ContextWarningPercent;
}
