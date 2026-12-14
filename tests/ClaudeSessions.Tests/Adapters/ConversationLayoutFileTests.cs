using System;
using ClaudeSessions.Adapters;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Adapters;

/// <summary>Keeping the zoom and the list width of the Conversations window between two runs.</summary>
// category N/A §13.4 (malicious): the file is the user's own, in their local application data; no trust boundary is crossed.
public sealed class ConversationLayoutFileTests : IDisposable
{
    private readonly TempFolder _folder = new();

    /// <summary>What was saved is read back.</summary>
    [Fact]
    public void Reads_back_what_was_saved()
    {
        ConversationLayoutFile file = new(_folder.File("conversations.json"));

        file.Save(new ConversationLayout(1.4, 360));

        Assert.Equal(new ConversationLayout(1.4, 360), file.Load());
    }

    /// <summary>The local model turned on is read back; a file written before the choice existed leaves it off.</summary>
    [Fact]
    public void Reads_back_the_local_model_and_leaves_it_off_in_an_older_file()
    {
        ConversationLayoutFile file = new(_folder.File("conversations.json"));
        file.Save(new ConversationLayout(1.4, 360, LocalModel: true));
        ConversationLayoutFile older = new(_folder.Write("older.json", """{"Zoom":1.2,"ListWidth":300}"""));

        Assert.Equal(new ConversationLayout(1.4, 360, LocalModel: true), file.Load());
        Assert.False(older.Load().LocalModel);
    }

    /// <summary>A file of the WPF app, which kept the zoom alone, keeps its zoom and gets the default width.</summary>
    [Fact]
    public void Reads_the_zoom_of_a_file_without_a_width()
    {
        ConversationLayoutFile file = new(_folder.Write("conversations.json", """{"Zoom":1.2}"""));

        ConversationLayout layout = file.Load();

        Assert.Equal(new ConversationLayout(1.2, ConversationLayout.Default.ListWidth), layout);
    }

    /// <summary>No file, or one that is not JSON, gives the defaults.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("{not json")]
    [InlineData("")]
    public void Gives_the_defaults_without_a_readable_file(string? content)
    {
        string path = content is null ? _folder.File("conversations.json") : _folder.Write("conversations.json", content);

        ConversationLayout layout = new ConversationLayoutFile(path).Load();

        Assert.Equal(ConversationLayout.Default, layout);
    }

    /// <summary>Values out of their bounds, as a hand-edited file may hold, are brought within them.</summary>
    [Fact]
    public void Brings_values_within_their_bounds()
    {
        ConversationLayoutFile file = new(_folder.Write("conversations.json", """{"Zoom":40,"ListWidth":-5}"""));

        ConversationLayout layout = file.Load();

        Assert.Equal(new ConversationLayout(ConversationLayout.MaxZoom, ConversationLayout.MinListWidth), layout);
    }

    /// <summary>A folder that cannot be written loses the preferences without failing.</summary>
    [Fact]
    public void A_failed_save_is_ignored()
    {
        string blocker = _folder.Write("blocker", "a file where a folder is needed");
        ConversationLayoutFile file = new(System.IO.Path.Combine(blocker, "conversations.json"));

        Exception? thrown = Record.Exception(() => file.Save(new ConversationLayout(1.5, 300)));

        Assert.Null(thrown);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _folder.Dispose();
    }
}
