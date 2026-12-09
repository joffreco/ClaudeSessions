using System;
using System.IO;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Bridge;

/// <summary>Saving the images of a message where the sessions read them, on this computer.</summary>
// category N/A §13.4 (malicious): the caller chooses neither the name nor the folder, and the bridge checks the size and the extension before this adapter (BridgeServer).
public sealed class LocalImageDropTests : IDisposable
{
    private const string WslFolder = "/home/joff/.claude/session-images";
    private readonly TempFolder _folder = new();

    /// <summary>An image is saved in the folder under a new name, and its WSL path is returned.</summary>
    [Fact]
    public async Task Saves_an_image_and_gives_its_wsl_path()
    {
        LocalImageDrop drop = new(new BridgeImages(_folder.Path, WslFolder));
        byte[] png = [0x89, 0x50, 0x4E, 0x47];

        string path = await drop.SaveAsync(png, "png");

        Assert.StartsWith(WslFolder + "/", path);
        Assert.EndsWith(".png", path);
        Assert.Equal(png, File.ReadAllBytes(Path.Combine(_folder.Path, Path.GetFileName(path))));
    }

    /// <summary>Two images saved in a row never overwrite each other.</summary>
    [Fact]
    public async Task Never_overwrites_an_earlier_image()
    {
        LocalImageDrop drop = new(new BridgeImages(_folder.Path, WslFolder + "/"));

        string first = await drop.SaveAsync([1], "png");
        string second = await drop.SaveAsync([2], "png");

        Assert.NotEqual(first, second);
        Assert.Equal(2, Directory.GetFiles(_folder.Path).Length);
    }

    /// <summary>A folder that cannot be created makes the save fail, so the message is not sent without its image.</summary>
    [Fact]
    public async Task Fails_when_the_folder_cannot_be_made()
    {
        string blocker = _folder.Write("blocker", "a file where a folder is needed");
        LocalImageDrop drop = new(new BridgeImages(Path.Combine(blocker, "images"), WslFolder));

        await Assert.ThrowsAnyAsync<IOException>(() => drop.SaveAsync([1], "png"));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _folder.Dispose();
    }
}
