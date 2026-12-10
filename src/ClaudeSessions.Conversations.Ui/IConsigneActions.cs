using ClaudeSessions.Adapters.Consignes.Markdown;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// What the user can do in a consigne drawn by <see cref="MarkdownView"/>: tick its tasks, send results from its
/// fields and fold its sections, the state kept outside the drawing.
/// </summary>
internal interface IConsigneActions
{
    /// <summary>Tells whether a task is ticked.</summary>
    /// <param name="index">The task's position.</param>
    /// <returns>True when ticked.</returns>
    bool IsTicked(int index);

    /// <summary>Ticks or unticks a task.</summary>
    /// <param name="item">The task.</param>
    /// <param name="ticked">Its new state.</param>
    /// <returns>False when it failed and the box goes back.</returns>
    bool Tick(ListItemBlock item, bool ticked);

    /// <summary>The result last sent from a field.</summary>
    /// <param name="name">The field's name.</param>
    /// <returns>The text sent; empty when none was.</returns>
    string ResultOf(string name);

    /// <summary>Sends the session what the user pasted in a field.</summary>
    /// <param name="name">The field's name.</param>
    /// <param name="text">What the user pasted.</param>
    /// <returns>True when sent.</returns>
    bool SendResult(string name, string text);

    /// <summary>Tells whether a section is folded.</summary>
    /// <param name="heading">The text of the section's heading.</param>
    /// <param name="byDefault">Whether the section is folded by default now (marked folded, or every step ticked).</param>
    /// <returns>True when folded.</returns>
    bool IsFolded(string heading, bool byDefault);

    /// <summary>Records that the user folded or unfolded a section.</summary>
    /// <param name="heading">The text of the section's heading.</param>
    /// <param name="folded">The new state.</param>
    /// <param name="byDefault">Whether the section is folded by default now.</param>
    void SetFolded(string heading, bool folded, bool byDefault);
}
