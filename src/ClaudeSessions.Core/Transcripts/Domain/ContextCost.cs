using System.Collections.Generic;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>
/// What finished tool calls put in the model's context: the lines and images of their results, and an estimate in
/// tokens, about four characters a token and a flat cost per image.
/// </summary>
/// <param name="Lines">Lines of text of the results.</param>
/// <param name="Images">Images in the results.</param>
/// <param name="Tokens">Estimated tokens.</param>
public sealed record ContextCost(int Lines, int Images, int Tokens)
{
    /// <summary>Characters counted as one token.</summary>
    public const int CharactersPerToken = 4;

    /// <summary>Tokens counted for an image, that of a screenshot of about a megapixel.</summary>
    public const int TokensPerImage = 1_500;

    /// <summary>The cost of the calls whose result came back.</summary>
    /// <param name="calls">The calls.</param>
    /// <returns>Their cost; null when none came back yet.</returns>
    public static ContextCost? Of(IEnumerable<ToolCall> calls)
    {
        ResultSize total = ResultSize.None;
        bool any = false;
        foreach (ToolCall call in calls)
        {
            if (call.Result is ToolResult result)
            {
                any = true;
                total = total.Plus(result.Measured);
            }
        }
        if (!any)
        {
            return null;
        }
        int tokens = (total.Characters + CharactersPerToken - 1) / CharactersPerToken + total.Images * TokensPerImage;
        return new ContextCost(total.Lines, total.Images, tokens);
    }
}
