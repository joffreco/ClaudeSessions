using System;
using System.Collections.Generic;
using System.IO;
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
