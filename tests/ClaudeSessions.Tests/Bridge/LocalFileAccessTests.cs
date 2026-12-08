using System.Text;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Bridge;

/// <summary>Reading parts of the files of this computer.</summary>
public sealed class LocalFileAccessTests
{
    /// <summary>A negative offset reads the end of the file, or all of it when shorter.</summary>
    [Fact]
    public void Reads_the_end_of_a_file()
    {
        using TempFolder folder = new();
        string file = folder.Write("a.txt", "0123456789");

        FileSlice tail = LocalFileAccess.Instance.Read(file, -4, 100)!;
        FileSlice whole = LocalFileAccess.Instance.Read(file, -40, 100)!;

        Assert.Equal(("6789", 6L, 10L), (Encoding.ASCII.GetString(tail.Data), tail.Offset, tail.Size));
        Assert.Equal(("0123456789", 0L), (Encoding.ASCII.GetString(whole.Data), whole.Offset));
    }

    /// <summary>A read stops at its length and at the end of the file; past the end it is empty but tells the size.</summary>
    [Fact]
    public void Bounds_a_read()
    {
        using TempFolder folder = new();
        string file = folder.Write("a.txt", "0123456789");

        FileSlice part = LocalFileAccess.Instance.Read(file, 2, 3)!;
        FileSlice beyond = LocalFileAccess.Instance.Read(file, 20, 3)!;

        Assert.Equal(("234", false), (Encoding.ASCII.GetString(part.Data), part.ReachesEnd));
        Assert.Equal((0, 10L, true), (beyond.Data.Length, beyond.Size, beyond.ReachesEnd));
        Assert.Null(LocalFileAccess.Instance.Read(folder.File("absent"), 0, 3));
        Assert.Null(LocalFileAccess.Instance.ReadSmall(file, 5));
    }

    /// <summary>A file is found in the subfolders of a folder, not deeper.</summary>
    [Fact]
    public void Finds_a_file_in_the_subfolders()
    {
        using TempFolder folder = new();
        string found = folder.Write("p1/s.jsonl", "");
        folder.Write("p2/deeper/t.jsonl", "");

        Assert.Equal(found, LocalFileAccess.Instance.Find(folder.Path, "s.jsonl"));
        Assert.Null(LocalFileAccess.Instance.Find(folder.Path, "t.jsonl"));
        Assert.Null(LocalFileAccess.Instance.Find(folder.File("absent"), "s.jsonl"));
    }
}
