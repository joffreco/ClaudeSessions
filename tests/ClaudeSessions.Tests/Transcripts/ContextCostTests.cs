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

    /// <summary>The cost of calls adds their results: about four characters a token, a flat cost per image.</summary>
    [Fact]
    public void Adds_the_results_of_calls()
    {
        ToolCall bash = new("t1", "Bash", "{}", new ToolResult("12345\n123", false));
        ToolCall read = new("t2", "Read", "{}", new ToolResult("[image]", false));
        ToolCall running = new("t3", "Bash", "{}", null);

        ContextCost? cost = ContextCost.Of([bash, read, running]);

        Assert.Equal(new ContextCost(2, 1, 3 + ContextCost.TokensPerImage), cost);
    }

    /// <summary>A size measured before the text was cut wins over the cut text.</summary>
    [Fact]
    public void Counts_the_whole_result_rather_than_its_cut_text()
    {
        ToolCall read = new("t1", "Read", "{}", new ToolResult("début…", false, Size: new ResultSize(1_850, 96_000, 0)));

        Assert.Equal(new ContextCost(1_850, 0, 24_000), ContextCost.Of([read]));
    }
}
