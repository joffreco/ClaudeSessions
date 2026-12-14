using System;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>The operations a device asks of the bridge, each one JSON line of <see cref="BridgeRequest"/>.</summary>
internal static class BridgeOperations
{
    /// <summary>Returns the <see cref="BridgeRoots"/>.</summary>
    public const string Hello = "hello";

    /// <summary>Reads part of a file under the roots, as <see cref="Files.IFileAccess.Read"/>.</summary>
    public const string Read = "read";

    /// <summary>Looks for a transcript in the projects folder, as <see cref="Files.IFileAccess.Find"/>.</summary>
    public const string Find = "find";

    /// <summary>Carries out a line of <see cref="Transcripts.SessionCommandProtocol"/>.</summary>
    public const string Command = "command";

    /// <summary>Saves an image sent with a message in the session images folder, the only write of the bridge.</summary>
    public const string Image = "image";

    /// <summary>
    /// Answers once one of the files, as the device last read them, is no longer so, or after the wait asked; a newer
    /// watch of the same connection ends the one before, unchanged.
    /// </summary>
    public const string Watch = "watch";
}

/// <summary>A file as a device last read it, for <see cref="BridgeOperations.Watch"/>.</summary>
/// <param name="Path">The file.</param>
/// <param name="Exists">Whether it existed.</param>
/// <param name="Size">Its size.</param>
/// <param name="LastWrite">When it was last written.</param>
internal sealed record WatchedFile(string Path, bool Exists, long Size, DateTimeOffset LastWrite);

/// <summary>A request of a device to the bridge, one JSON line.</summary>
/// <param name="Id">Chosen by the device, repeated in the answer, so that requests can overlap.</param>
/// <param name="Operation">One of <see cref="BridgeOperations"/>.</param>
internal sealed record BridgeRequest(long Id, string Operation)
{
    /// <summary>Gets the file, for <see cref="BridgeOperations.Read"/>.</summary>
    public string? Path { get; init; }

    /// <summary>Gets where to start reading; negative from the end.</summary>
    public long Offset { get; init; }

    /// <summary>Gets the most bytes to read.</summary>
    public int Length { get; init; }

    /// <summary>Gets the folder, for <see cref="BridgeOperations.Find"/>.</summary>
    public string? Directory { get; init; }

    /// <summary>Gets the file name, for <see cref="BridgeOperations.Find"/>.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the command line, for <see cref="BridgeOperations.Command"/>.</summary>
    public string? Line { get; init; }

    /// <summary>Gets the image's bytes, for <see cref="BridgeOperations.Image"/>, whose <see cref="Name"/> holds the extension.</summary>
    public byte[]? Data { get; init; }

    /// <summary>Gets the files to watch, for <see cref="BridgeOperations.Watch"/>.</summary>
    public WatchedFile[]? Files { get; init; }

    /// <summary>Gets the longest wait in milliseconds, for <see cref="BridgeOperations.Watch"/>.</summary>
    public int WaitMilliseconds { get; init; }
}

/// <summary>The answer of the bridge to a request, one JSON line.</summary>
/// <param name="Id">The request's identifier.</param>
internal sealed record BridgeResponse(long Id)
{
    /// <summary>Gets why the request failed; null on success.</summary>
    public string? Error { get; init; }

    /// <summary>Gets the roots, for <see cref="BridgeOperations.Hello"/>.</summary>
    public BridgeRoots? Roots { get; init; }

    /// <summary>Gets a value indicating whether the file read exists.</summary>
    public bool Exists { get; init; }

    /// <summary>Gets where the bytes read start.</summary>
    public long Offset { get; init; }

    /// <summary>Gets the size of the file read.</summary>
    public long Size { get; init; }

    /// <summary>Gets when the file read was last written.</summary>
    public DateTimeOffset LastWrite { get; init; }

    /// <summary>Gets the bytes read.</summary>
    public byte[]? Data { get; init; }

    /// <summary>Gets the file found, for <see cref="BridgeOperations.Find"/>, or the WSL path of the image saved, for <see cref="BridgeOperations.Image"/>.</summary>
    public string? Path { get; init; }

    /// <summary>Gets the answer line of a command; null when it was left unanswered.</summary>
    public string? Answer { get; init; }

    /// <summary>Gets a value indicating whether a watched file changed, for <see cref="BridgeOperations.Watch"/>.</summary>
    public bool Changed { get; init; }
}
