namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>The size of a whole tool result as the model received it, measured before its text was cut for display.</summary>
/// <param name="Lines">Its lines of text, the lines that only hold an image left out.</param>
/// <param name="Characters">Its characters of text, line breaks included.</param>
/// <param name="Images">Its images.</param>
public sealed record ResultSize(int Lines, int Characters, int Images)
{
    /// <summary>How an image appears in a tool result's text.</summary>
    public const string ImageMark = "[image]";

    /// <summary>An empty result.</summary>
    public static readonly ResultSize None = new(0, 0, 0);

    /// <summary>Measures a whole text, each image appearing as <see cref="ImageMark"/> on a line of its own.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Its size.</returns>
    public static ResultSize Of(string text)
    {
        string trimmed = text.TrimEnd('\n');
        if (trimmed.Length == 0)
        {
            return None;
        }
        int lines = 0;
        int characters = 0;
        int images = 0;
        foreach (string line in trimmed.Split('\n'))
        {
            if (line == ImageMark)
            {
                images++;
                continue;
            }
            lines++;
            characters += line.Length + 1;
        }
        return new ResultSize(lines, characters, images);
    }

    /// <summary>This size and another one together.</summary>
    /// <param name="other">The other size.</param>
    /// <returns>Their sum.</returns>
    public ResultSize Plus(ResultSize other)
    {
        return new ResultSize(Lines + other.Lines, Characters + other.Characters, Images + other.Images);
    }
}
