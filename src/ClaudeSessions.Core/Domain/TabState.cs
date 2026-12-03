namespace ClaudeSessions.Core.Domain;

/// <summary>
/// The state of a tab as ClaudeSessions paints it, published so that every Conversations shows the same:
/// the mark in front of its title, and what it expects from the user.
/// </summary>
/// <param name="Mark">The mark: nothing, the green ✳ or a spinner.</param>
/// <param name="Attention">What it expects from the user.</param>
public sealed record TabState(TabMark Mark, TabAttention Attention)
{
    /// <summary>A tab whose session does not run and that expects nothing.</summary>
    public static TabState Quiet { get; } = new(TabMark.None, TabAttention.None);
}
