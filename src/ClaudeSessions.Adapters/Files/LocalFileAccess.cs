using System;
using System.IO;

namespace ClaudeSessions.Adapters.Files;

/// <summary>The files of this computer, read shared with the processes that write them.</summary>
public sealed class LocalFileAccess : IFileAccess
{
    /// <summary>Gets the instance every local adapter uses by default.</summary>
    public static LocalFileAccess Instance { get; } = new();

    /// <inheritdoc />
    public FileSlice? Read(string path, long offset, int maxLength)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        DateTimeOffset lastWrite = File.GetLastWriteTimeUtc(path);
        long size = stream.Length;
        long start = offset < 0 ? Math.Max(0, size + offset) : offset;
        int length = (int)Math.Clamp(size - start, 0, Math.Max(0, maxLength));
        byte[] data = new byte[length];
        if (length > 0)
        {
            stream.Seek(start, SeekOrigin.Begin);
            stream.ReadExactly(data);
        }
        return new FileSlice(start, size, lastWrite, data);
    }

    /// <inheritdoc />
    public string? Find(string directory, string name)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }
        foreach (string folder in Directory.EnumerateDirectories(directory))
        {
            string candidate = Path.Combine(folder, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    /// <inheritdoc />
    public void Delete(string path)
    {
        File.Delete(path);
    }
}
