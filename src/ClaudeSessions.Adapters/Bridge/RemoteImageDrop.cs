using System;
using System.IO;
using System.Threading.Tasks;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>Saves the images of a message on the computer running the bridge, from another device.</summary>
/// <param name="connection">The connection to the bridge.</param>
public sealed class RemoteImageDrop(BridgeConnection connection) : IImageDrop
{
    // An image over mobile data takes longer than a read.
    private static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(2);

    /// <inheritdoc />
    public async Task<string> SaveAsync(byte[] data, string extension)
    {
        if (data.Length > BridgeServer.MaxImageBytes)
        {
            throw new IOException($"L'image dépasse {BridgeServer.MaxImageBytes / 1024 / 1024} Mo.");
        }
        BridgeResponse response = await connection.CallAsync(new BridgeRequest(0, BridgeOperations.Image) { Data = data, Name = extension }, UploadTimeout).ConfigureAwait(false);
        return response.Path ?? throw new IOException(response.Error == "refused" ? "Le PC a refusé l'image." : "Le PC n'a pas pu enregistrer l'image : " + response.Error);
    }
}
