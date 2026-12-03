namespace ClaudeSessions.Adapters.Files;

/// <summary>Reads built on <see cref="IFileAccess"/>.</summary>
public static class FileAccessExtensions
{
    /// <summary>Reads a whole small file, such as a record or a settings file.</summary>
    /// <param name="files">The file access.</param>
    /// <param name="path">The file.</param>
    /// <param name="maxBytes">Largest size accepted.</param>
    /// <returns>Its bytes, or null when it does not exist or is larger than <paramref name="maxBytes"/>.</returns>
    public static byte[]? ReadSmall(this IFileAccess files, string path, int maxBytes)
    {
        FileSlice? slice = files.Read(path, 0, maxBytes);
        return slice is null || slice.Size > maxBytes || !slice.ReachesEnd ? null : slice.Data;
    }
}
