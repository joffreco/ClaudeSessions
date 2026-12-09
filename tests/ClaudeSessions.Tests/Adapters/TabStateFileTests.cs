using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Adapters;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Adapters;

/// <summary>The file through which ClaudeSessions publishes the state of its tabs for Conversations.</summary>
public sealed class TabStateFileTests : IDisposable
{
    private static readonly TabId Working = new(Guid.Parse("11111111-0000-0000-0000-000000000001"));
    private static readonly TabId Finished = new(Guid.Parse("11111111-0000-0000-0000-000000000002"));
    private static readonly TabId Quiet = new(Guid.Parse("11111111-0000-0000-0000-000000000003"));

    private readonly TempFolder _folder = new();

    /// <summary>Deletes the folder.</summary>
    public void Dispose()
    {
        _folder.Dispose();
    }

    /// <summary>What ClaudeSessions publishes, Conversations reads back, without the quiet tabs.</summary>
    [Fact]
    public async Task Reads_back_what_was_published()
    {
        TabStateFile file = new(_folder.File("tab-states.json"));

        file.Publish(new Dictionary<TabId, TabState>
        {
            [Working] = new(TabMark.Working, TabAttention.None),
            [Finished] = new(TabMark.Idle, TabAttention.Approval),
            [Quiet] = TabState.Quiet,
        });
        IReadOnlyDictionary<TabId, TabState> states = await file.ReadAsync();

        Assert.Equal(2, states.Count);
        Assert.Equal(new TabState(TabMark.Working, TabAttention.None), states[Working]);
        Assert.Equal(new TabState(TabMark.Idle, TabAttention.Approval), states[Finished]);
    }

    /// <summary>The prompt Claude Code suggests goes with its tab's state; a blank one reads as none.</summary>
    [Fact]
    public async Task Carries_the_suggested_prompt()
    {
        TabStateFile file = new(_folder.File("tab-states.json"));

        file.Publish(new Dictionary<TabId, TabState>
        {
            [Finished] = new(TabMark.Idle, TabAttention.None, Suggestion: "meteo varennes sur 3 jours"),
            [Working] = new(TabMark.Idle, TabAttention.None, Suggestion: "  "),
        });
        IReadOnlyDictionary<TabId, TabState> states = await file.ReadAsync();

        Assert.Equal(("meteo varennes sur 3 jours", (string?)null), (states[Finished].Suggestion, states[Working].Suggestion));
    }

    /// <summary>
    /// A suggestion longer than the limit, as a file written by hand or a damaged bridge could hold, is read cut to the
    /// limit, never inside a character written on two code units.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Cuts_a_suggestion_too_long_on_a_character(int shift)
    {
        string path = _folder.File("tab-states.json");
        string suggestion = new string('x', TabState.MaxSuggestionLength - 1 - shift) + string.Concat(Enumerable.Repeat("😀", 10));
        File.WriteAllText(path, JsonSerializer.Serialize(new { tabs = new[] { new { tab = Finished.ToString(), mark = "Idle", attention = "None", suggestion } } }));

        string read = (await new TabStateFile(path).ReadAsync())[Finished].Suggestion!;

        Assert.InRange(read.Length, TabState.MaxSuggestionLength - 1, TabState.MaxSuggestionLength);
        Assert.False(char.IsHighSurrogate(read[^1]));
    }

    /// <summary>How full a tab's context is goes with its state, and marks it from 60 %.</summary>
    [Fact]
    public async Task Carries_how_full_the_context_is()
    {
        TabStateFile file = new(_folder.File("tab-states.json"));

        file.Publish(new Dictionary<TabId, TabState>
        {
            [Working] = new(TabMark.Working, TabAttention.None, 72),
            [Finished] = new(TabMark.Idle, TabAttention.None, 40),
        });
        IReadOnlyDictionary<TabId, TabState> states = await file.ReadAsync();

        Assert.Equal(72, states[Working].ContextPercent);
        Assert.True(states[Working].ContextFilling);
        Assert.False(states[Finished].ContextFilling);
        Assert.False(new TabState(TabMark.Idle, TabAttention.None).ContextFilling);
    }

    /// <summary>The same states are not written again, so that a spinner frame does not touch the file.</summary>
    [Fact]
    public void Writes_only_when_a_state_changes()
    {
        string path = _folder.File("tab-states.json");
        TabStateFile file = new(path);
        Dictionary<TabId, TabState> states = new() { [Working] = new(TabMark.Working, TabAttention.None) };
        file.Publish(states);
        File.Delete(path);

        file.Publish(states);
        Assert.False(File.Exists(path));

        file.Publish(new Dictionary<TabId, TabState>());
        Assert.True(File.Exists(path));
    }

    /// <summary>Without a file, or with a damaged one, no tab expects anything.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("{\"tabs\":[{\"tab\":")]
    [InlineData("{\"tabs\":[{\"tab\":\"pas un id\",\"working\":true,\"attention\":\"Finished\"},{\"tab\":\"11111111-0000-0000-0000-000000000002\",\"attention\":\"Inconnu\"}]}")]
    public async Task Reads_nothing_from_a_missing_or_damaged_file(string? content)
    {
        string path = _folder.File("tab-states.json");
        if (content is not null)
        {
            await File.WriteAllTextAsync(path, content);
        }

        Assert.Empty(await new TabStateFile(path).ReadAsync());
    }
}
