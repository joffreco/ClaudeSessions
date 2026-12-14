using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>What tool calls put in the model's context, shown under their line in Conversations.</summary>
public sealed class ContextCostTests
{
    /// <summary>A text is measured in lines and characters, its final line breaks and its images left out.</summary>
    [Fact]
    public void Measures_a_text()
    {
        Assert.Equal(new ResultSize(2, 4, 0), ResultSize.Of("a\nb\n\n"));
        Assert.Equal(new ResultSize(1, 3, 1), ResultSize.Of("ok\n[image]"));
        Assert.Equal(ResultSize.None, ResultSize.Of(""));
        Assert.Equal(ResultSize.None, ResultSize.Of("\n"));
    }

    /// <summary>Calls still running cost nothing yet; with none come back, there is nothing to show.</summary>
    [Fact]
    public void Has_no_cost_before_a_result()
    {
        Assert.Null(ContextCost.Of([new ToolCall("t1", "Bash", "{}", null)]));
    }

    /// <summary>
    /// The estimated cost of calls adds their arguments and their results: about four characters a token, a flat cost
    /// per image.
    /// </summary>
    [Fact]
    public void Adds_the_arguments_and_results_of_calls()
    {
        ToolCall bash = new("t1", "Bash", "{}", new ToolResult("12345\n123", false));
        ToolCall read = new("t2", "Read", "{}", new ToolResult("[image]", false));
        ToolCall running = new("t3", "Bash", "{\"command\":\"sleep 9\"}", null);

        ContextCost? cost = ContextCost.Of([bash, read, running]);

        // 10 characters of results and 4 of arguments: 4 tokens.
        Assert.Equal(new ContextCost(2, 1, 4 + ContextCost.TokensPerImage), cost);
    }

    /// <summary>Sizes measured before the texts were cut win over the cut texts.</summary>
    [Fact]
    public void Counts_whole_arguments_and_results_rather_than_their_cut_text()
    {
        ToolCall write = new("t1", "Write", "{\"content\":\"début…", new ToolResult("début…", false, Size: new ResultSize(1_850, 96_000, 0)), InputLength: 4_000);

        Assert.Equal(new ContextCost(1_850, 0, 25_000), ContextCost.Of([write]));
    }

    /// <summary>The calls of a reply that knows what it added cost that, exactly, when they are all its calls.</summary>
    [Fact]
    public void Takes_what_the_reply_added_for_all_its_calls()
    {
        ToolCall first = new("t1", "Bash", "{}", new ToolResult("un", false));
        ToolCall second = new("t2", "Bash", "{}", new ToolResult("deux", false));
        AssistantMessage reply = new(null, [first, new AssistantText("Puis"), second], AddedTokens: 353);

        Assert.Equal(new ContextCost(2, 0, 353, Exact: true), ContextCost.Of([first, second], reply));
        // Some of its calls only: an estimate, the reply's tokens covering the others too.
        Assert.False(ContextCost.Of([first], reply)!.Exact);
        Assert.False(ContextCost.Of([first, second], reply with { AddedTokens = null })!.Exact);
    }
}
