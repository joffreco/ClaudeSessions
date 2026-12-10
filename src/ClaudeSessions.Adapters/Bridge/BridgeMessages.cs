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

    /// <summary>Reads the model chat, as <see cref="ModelChat.IModelChat.ReadAsync"/>.</summary>
    public const string ModelRead = "model-read";

    /// <summary>Sends a message to the model chat, as <see cref="ModelChat.IModelChat.SendAsync"/>.</summary>
    public const string ModelSend = "model-send";

    /// <summary>Clears the model chat, as <see cref="ModelChat.IModelChat.ClearAsync"/>.</summary>
    public const string ModelClear = "model-clear";
}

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

    /// <summary>Gets the message, for <see cref="BridgeOperations.ModelSend"/>.</summary>
    public string? Text { get; init; }

    /// <summary>Gets how many messages the device already has, for <see cref="BridgeOperations.ModelRead"/>.</summary>
    public int After { get; init; }

    /// <summary>Gets how long the answer may wait for new messages, in seconds, for <see cref="BridgeOperations.ModelRead"/>.</summary>
    public int Wait { get; init; }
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

    /// <summary>Gets the answer line of a command, null when it was left unanswered, or the model chat's JSON.</summary>
    public string? Answer { get; init; }
}
