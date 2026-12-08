using System;
using System.IO;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Adapters;

/// <summary>Reading the compactions the hook says are under way.</summary>
public sealed class CompactionSignalFilesTests : IDisposable
{
    private static readonly TabId Tab = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"));
    private static readonly DateTimeOffset Started = new(2026, 12, 8, 19, 9, 58, 51, TimeSpan.Zero);
    private readonly TempFolder _folder = new();

    /// <summary>A /compact typed by the user, and one Claude Code started on its own, with the time the hook wrote.</summary>
    [Theory]
    [InlineData("manual", false)]
    [InlineData("auto", true)]
    public async Task Reads_a_compaction_with_its_start(string trigger, bool automatic)
    {
        Signal($$"""{"trigger":"{{trigger}}","session_id":"abc-1","started_at":"2026-12-08T19:09:58.051Z"}""");

        CompactionSignal? signal = await new CompactionSignalFiles(_folder.Path).ReadAsync(Tab);

        Assert.Equal(new CompactionSignal(Started, automatic), signal);
    }

    /// <summary>A signal whose time or content cannot be read still tells of a compaction, started when it was written.</summary>
    [Theory]
    [InlineData("""{"trigger":"manual","session_id":"abc-1"}""")]
    [InlineData("""{"trigger":"manual","started_at":"hier"}""")]
    [InlineData("{not json")]
    [InlineData("")]
    public async Task Falls_back_on_the_file_time(string content)
    {
        string path = Signal(content);
        DateTimeOffset written = new(2026, 12, 8, 19, 10, 0, TimeSpan.Zero);
        File.SetLastWriteTimeUtc(path, written.UtcDateTime);

        CompactionSignal? signal = await new CompactionSignalFiles(_folder.Path).ReadAsync(Tab);

        Assert.Equal(new CompactionSignal(written, false), signal);
    }

    /// <summary>No signal file means no compaction.</summary>
    [Fact]
    public async Task Reads_nothing_without_a_signal()
    {
        CompactionSignal? signal = await new CompactionSignalFiles(_folder.Path).ReadAsync(Tab);

        Assert.Null(signal);
    }

    /// <summary>A signal too large to be the hook's is not read.</summary>
    [Fact]
    public async Task Reads_nothing_from_an_oversized_signal()
    {
        Signal("{\"trigger\":\"manual\",\"pad\":\"" + new string('x', CompactionSignalFiles.MaxSignalBytes) + "\"}");

        CompactionSignal? signal = await new CompactionSignalFiles(_folder.Path).ReadAsync(Tab);

        Assert.Null(signal);
    }

    /// <summary>Files out of reach mean no compaction.</summary>
    [Fact]
    public async Task Reads_nothing_when_files_are_out_of_reach()
    {
        Signal("""{"trigger":"manual","started_at":"2026-12-08T19:09:58.051Z"}""");

        CompactionSignal? signal = await new CompactionSignalFiles(_folder.Path, new UnreachableFileAccess()).ReadAsync(Tab);

        Assert.Null(signal);
    }

    /// <summary>A signal is read by its tab's name only: a path in its place reaches nothing else.</summary>
    [Fact]
    public async Task Reads_only_its_own_tab()
    {
        Signal("""{"trigger":"manual","started_at":"2026-12-08T19:09:58.051Z"}""");

        Assert.Null(await new CompactionSignalFiles(_folder.Path).ReadAsync(new TabId(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"))));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _folder.Dispose();
    }

    private string Signal(string content)
    {
        return _folder.Write(Tab + ".compacting", content);
    }
}
