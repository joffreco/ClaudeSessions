using System;
using System.IO;
using System.Threading.Tasks;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>
/// Saves the images of a message in the folder of this computer that the sessions read through WSL, under a name of
/// its own and never over an existing file: for Conversations on this computer and for the devices the bridge serves.
/// </summary>
/// <param name="images">The folder, as Windows and as WSL name it.</param>
public sealed class LocalImageDrop(BridgeImages images) : IImageDrop
{
    /// <inheritdoc />
    public Task<string> SaveAsync(byte[] data, string extension)
    {
        return Task.Run(() => Save(data, extension));
    }

    /// <summary>Saves an image under a new name.</summary>
    /// <param name="data">The image file's bytes.</param>
    /// <param name="extension">Its extension, such as <c>png</c>.</param>
    /// <returns>Its WSL path.</returns>
    /// <exception cref="IOException">The image could not be saved.</exception>
    public string Save(byte[] data, string extension)
    {
        Directory.CreateDirectory(images.Folder);
        string name = ImagePrompt.FileName(DateTime.Now, extension);
        using (FileStream file = new(Path.Combine(images.Folder, name), FileMode.CreateNew, FileAccess.Write))
        {
            file.Write(data);
        }
        return images.WslFolder.TrimEnd('/') + "/" + name;
    }
}
