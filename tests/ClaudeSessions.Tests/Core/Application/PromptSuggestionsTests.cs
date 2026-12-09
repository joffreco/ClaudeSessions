using System;
using System.Collections.Generic;
using ClaudeSessions.Core.Application;
using ClaudeSessions.Core.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Core.Application;

/// <summary>Which suggested prompt each tab publishes, from what its screen shows and what it does.</summary>
public sealed class PromptSuggestionsTests
{
    private static readonly TabId Tab = new(Guid.Parse("22222222-0000-0000-0000-000000000001"));
    private static readonly TabId Other = new(Guid.Parse("22222222-0000-0000-0000-000000000002"));

    /// <summary>A suggestion read is reported as a change only when it appears, changes or goes.</summary>
    [Fact]
    public void Reports_only_the_changes()
    {
        PromptSuggestions suggestions = new();

        bool[] changes =
        [
            suggestions.Update(Read("meteo")),
            suggestions.Update(Read("meteo")),
            suggestions.Update(Read("pluie")),
            suggestions.Update(Read(null)),
            suggestions.Update(Read(null)),
        ];

        Assert.Equal([true, false, true, true, false], changes);
        Assert.Null(suggestions.Shown(Tab, TabMark.Idle));
    }

    /// <summary>A tab that works again loses its suggestion at once: the previous turn's never shows after the next one.</summary>
    [Fact]
    public void Forgets_the_suggestion_of_a_tab_that_works()
    {
        PromptSuggestions suggestions = new();
        suggestions.Update(Read("meteo"));

        string? waiting = suggestions.Shown(Tab, TabMark.Idle);
        string? working = suggestions.Shown(Tab, TabMark.Working);
        string? waitingAgain = suggestions.Shown(Tab, TabMark.Idle);

        Assert.Equal(("meteo", (string?)null, (string?)null), (waiting, working, waitingAgain));
    }

    /// <summary>A tab whose screen was not read keeps its suggestion; a tab closed loses it.</summary>
    [Fact]
    public void Keeps_the_tabs_not_read_and_forgets_the_closed_ones()
    {
        PromptSuggestions suggestions = new();
        suggestions.Update(new Dictionary<TabId, string?> { [Tab] = "meteo", [Other] = "pluie" });

        suggestions.Update(new Dictionary<TabId, string?>());
        suggestions.Keep(new HashSet<TabId> { Tab });

        Assert.Equal(("meteo", (string?)null), (suggestions.Shown(Tab, TabMark.Idle), suggestions.Shown(Other, TabMark.Idle)));
    }

    /// <summary>A long suggestion is cut to the limit; a shorter one is kept whole.</summary>
    [Theory]
    [InlineData(10, 10)]
    [InlineData(TabState.MaxSuggestionLength, TabState.MaxSuggestionLength)]
    [InlineData(TabState.MaxSuggestionLength + 40, TabState.MaxSuggestionLength)]
    public void Cuts_a_long_suggestion(int length, int expected)
    {
        string cut = PromptSuggestions.Cut(new string('x', length));

        Assert.Equal(expected, cut.Length);
    }

    /// <summary>A character on two code units across the limit is left out whole.</summary>
    [Fact]
    public void Cuts_before_a_character_across_the_limit()
    {
        string suggestion = new string('x', TabState.MaxSuggestionLength - 1) + "😀";

        string cut = PromptSuggestions.Cut(suggestion);

        Assert.Equal(new string('x', TabState.MaxSuggestionLength - 1), cut);
    }

    // category N/A: malicious — the suggestion is text shown, never run; its length is bounded by Cut, tested above.

    private static Dictionary<TabId, string?> Read(string? suggestion)
    {
        return new Dictionary<TabId, string?> { [Tab] = suggestion };
    }
}
