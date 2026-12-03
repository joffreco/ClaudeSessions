using System.Threading.Tasks;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>Where the images sent with a message are saved, in a WSL folder the sessions can read.</summary>
public interface IImageDrop
{
    /// <summary>Saves an image under a new name.</summary>
    /// <param name="data">The image file's bytes.</param>
    /// <param name="extension">Its extension, such as <c>png</c> or <c>jpg</c>.</param>
    /// <returns>Its WSL path, to add to the message.</returns>
    /// <exception cref="System.IO.IOException">The image could not be saved.</exception>
    Task<string> SaveAsync(byte[] data, string extension);
}
