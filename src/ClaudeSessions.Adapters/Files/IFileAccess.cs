namespace ClaudeSessions.Adapters.Files;

/// <summary>
/// The few file operations the read adapters of Conversations need, so that they read the same files
/// on this computer (<see cref="LocalFileAccess"/>) or, from another device, through the bridge
/// (<see cref="Bridge.RemoteFileAccess"/>). Failures throw <see cref="System.IO.IOException"/> or
/// <see cref="System.UnauthorizedAccessException"/>, as file access does.
/// </summary>
public interface IFileAccess
{
    /// <summary>Reads part of a file, sharing it with its writer.</summary>
    /// <param name="path">The file.</param>
    /// <param name="offset">Where to start; a negative value counts from the end, so -n reads the last n bytes, or the whole file when shorter.</param>
    /// <param name="maxLength">Most bytes returned.</param>
    /// <returns>The bytes with the file's size and time, or null when the file does not exist.</returns>
    FileSlice? Read(string path, long offset, int maxLength);

    /// <summary>Looks for a file of a given name in the immediate subfolders of a folder.</summary>
    /// <param name="directory">The folder.</param>
    /// <param name="name">The file's name.</param>
    /// <returns>The path of the first file found, or null when none, or when the folder does not exist.</returns>
    string? Find(string directory, string name);

    /// <summary>Deletes a file if it exists; a remote access ignores the call.</summary>
    /// <param name="path">The file.</param>
    void Delete(string path);
}
