using System;

namespace ClaudeSessions.Adapters.Files;

/// <summary>Part of a file read at one moment, with the file's size and time at that moment.</summary>
/// <param name="Offset">Where the bytes start in the file.</param>
/// <param name="Size">The file's size when it was read.</param>
/// <param name="LastWrite">When the file was last written, as of the read.</param>
/// <param name="Data">The bytes read; empty at or beyond the end of the file.</param>
public sealed record FileSlice(long Offset, long Size, DateTimeOffset LastWrite, byte[] Data)
{
    /// <summary>Gets a value indicating whether the slice reaches the end of the file as it was read.</summary>
    public bool ReachesEnd => Offset + Data.Length >= Size;
}
