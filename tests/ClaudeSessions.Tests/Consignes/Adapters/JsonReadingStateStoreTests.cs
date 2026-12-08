using System;
using System.Collections.Generic;
using System.IO;
using ClaudeSessions.Adapters.Consignes;
using ClaudeSessions.Core.Consignes.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Consignes.Adapters;

/// <summary>Saving and loading what the user did with the consignes.</summary>
// category N/A §13.4 (malicious): the state file is written by the app itself in the user's profile; a broken file is covered below.
public sealed class JsonReadingStateStoreTests
{
    /// <summary>Seen versions, ticked tasks, sent results and fold choices survive a save and a load.</summary>
    [Fact]
    public void RoundTrips()
    {
        using TempFolder folder = new();
        JsonReadingStateStore store = new(Path.Combine(folder.Path, "sub", "state.json"));
        DateTimeOffset seen = new(2026, 11, 4, 10, 0, 0, TimeSpan.FromHours(-5));
        ReadingState state = new(new Dictionary<string, DateTimeOffset> { ["tab/one"] = seen }, [], [], []);
        state.SetTicked(new ConsigneKey("tab", "one"), 2, true);
        state.SetResult(new ConsigneKey("tab", "one"), "comptes", "id | n\n1 | 42");
        state.SetFolded(new ConsigneKey("tab", "one"), "G1 — essai", false, true);

        store.Save(state);
        ReadingState loaded = store.Load();

        Assert.Equal(seen, loaded.Seen["tab/one"]);
        Assert.True(loaded.IsTicked(new ConsigneKey("tab", "one"), 2));
        Assert.False(loaded.IsTicked(new ConsigneKey("tab", "one"), 1));
        Assert.Equal("id | n\n1 | 42", loaded.ResultOf(new ConsigneKey("tab", "one"), "comptes"));
        Assert.False(loaded.IsFolded(new ConsigneKey("tab", "one"), "G1 — essai", true));
    }

    /// <summary>A missing or broken file loads as an empty state.</summary>
    [Fact]
    public void BrokenFileIsEmpty()
    {
        using TempFolder folder = new();
        string file = folder.Write("state.json", "{cassé");

        Assert.Empty(new JsonReadingStateStore(file).Load().Seen);
        Assert.Empty(new JsonReadingStateStore(Path.Combine(folder.Path, "absent.json")).Load().Seen);
    }

    /// <summary>A state file written before fold choices existed loads with every section at its default fold.</summary>
    [Fact]
    public void Loads_default_folds_from_a_file_written_before_folds_existed()
    {
        using TempFolder folder = new();
        string file = folder.Write("state.json", "{\"seen\":{},\"ticked\":{\"tab/one\":[1]},\"results\":{}}");

        ReadingState loaded = new JsonReadingStateStore(file).Load();

        Assert.True(loaded.IsTicked(new ConsigneKey("tab", "one"), 1));
        Assert.True(loaded.IsFolded(new ConsigneKey("tab", "one"), "G1", true));
        Assert.False(loaded.IsFolded(new ConsigneKey("tab", "one"), "G1", false));
    }
}
