namespace ClaudeSessions.Ui;

/// <summary>The actions of a drawn Markdown document whose sections the user can fold, the fold state kept outside the drawing.</summary>
public interface IFoldingActions : IMarkdownActions
{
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
