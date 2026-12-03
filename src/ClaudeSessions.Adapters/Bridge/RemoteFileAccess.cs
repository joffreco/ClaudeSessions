using System.IO;
using ClaudeSessions.Adapters.Files;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>
/// The files of the computer running ClaudeSessions, read from another device through the bridge, so that the
/// same adapters read the same files there. The calls block until the bridge answers; the adapters make them
/// off the interface thread. Deleting is never done from a device.
/// </summary>
/// <param name="connection">The connection to the bridge.</param>
public sealed class RemoteFileAccess(BridgeConnection connection) : IFileAccess
{
    /// <inheritdoc />
    public FileSlice? Read(string path, long offset, int maxLength)
    {
        BridgeResponse response = Call(new BridgeRequest(0, BridgeOperations.Read) { Path = path, Offset = offset, Length = maxLength });
        return response.Exists ? new FileSlice(response.Offset, response.Size, response.LastWrite, response.Data ?? []) : null;
    }

    /// <inheritdoc />
    public string? Find(string directory, string name)
    {
        return Call(new BridgeRequest(0, BridgeOperations.Find) { Directory = directory, Name = name }).Path;
    }

    /// <inheritdoc />
    public void Delete(string path)
    {
    }

    private BridgeResponse Call(BridgeRequest request)
    {
        BridgeResponse response = connection.CallAsync(request).GetAwaiter().GetResult();
        return response.Error is null ? response : throw new IOException("The bridge refused the read: " + response.Error);
    }
}
