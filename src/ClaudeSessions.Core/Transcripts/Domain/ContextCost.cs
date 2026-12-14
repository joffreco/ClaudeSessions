using System.Collections.Generic;
using System.Linq;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>
/// What tool calls put in the model's context: the lines and images of their results, and the tokens of the calls and
/// their results, exact when the transcript tells them, else estimated at about four characters a token and a flat
/// cost per image.
/// </summary>
/// <param name="Lines">Lines of text of the results.</param>
/// <param name="Images">Images in the results.</param>
/// <param name="Tokens">Tokens of the calls' arguments and results.</param>
/// <param name="Exact">True when <paramref name="Tokens"/> was read from the transcript, false when estimated.</param>
public sealed record ContextCost(int Lines, int Images, int Tokens, bool Exact = false)
{
    /// <summary>Characters counted as one token.</summary>
    public const int CharactersPerToken = 4;

    /// <summary>Tokens counted for an image, that of a screenshot of about a megapixel.</summary>
    public const int TokensPerImage = 1_500;

    /// <summary>The estimated cost of the calls whose result came back: their arguments and their results.</summary>
    /// <param name="calls">The calls.</param>
    /// <returns>Their cost; null when none came back yet.</returns>
    public static ContextCost? Of(IEnumerable<ToolCall> calls)
    {
        ResultSize total = ResultSize.None;
        int input = 0;
        bool any = false;
        foreach (ToolCall call in calls)
        {
            if (call.Result is ToolResult result)
            {
                any = true;
                total = total.Plus(result.Measured);
                input += call.MeasuredInput;
            }
        }
        if (!any)
        {
            return null;
        }
        int characters = total.Characters + input;
        int tokens = (characters + CharactersPerToken - 1) / CharactersPerToken + total.Images * TokensPerImage;
        return new ContextCost(total.Lines, total.Images, tokens);
    }

    /// <summary>
    /// The cost of calls of a reply: exact when they are all of its calls and the reply knows what it added, estimated
    /// otherwise.
    /// </summary>
    /// <param name="calls">The calls.</param>
    /// <param name="reply">The reply that made them.</param>
    /// <returns>Their cost; null when none came back yet.</returns>
    public static ContextCost? Of(IReadOnlyList<ToolCall> calls, AssistantMessage reply)
    {
        ContextCost? estimate = Of(calls);
        return estimate is not null && reply.AddedTokens is int added && reply.Blocks.OfType<ToolCall>().Count() == calls.Count
            ? estimate with { Tokens = added, Exact = true }
            : estimate;
    }
}
