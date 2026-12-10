using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.ModelChat;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>The model chat used from another device, through the bridge, which relays it to the joff-quizz API.</summary>
/// <param name="connection">The connection to the bridge.</param>
public sealed class RemoteModelChat(BridgeConnection connection) : IModelChat
{
    /// <inheritdoc />
    public async Task<string> ReadAsync(int after, int waitSeconds, CancellationToken cancellation = default)
    {
        int wait = Math.Clamp(waitSeconds, 0, HttpModelChat.MaxWaitSeconds);
        BridgeRequest request = new(0, BridgeOperations.ModelRead) { After = after, Wait = wait };
        return Body(await CallAsync(request, connection.Timeout + TimeSpan.FromSeconds(wait), cancellation).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<string> SendAsync(string text, CancellationToken cancellation = default)
    {
        return Body(await CallAsync(new BridgeRequest(0, BridgeOperations.ModelSend) { Text = text }, null, cancellation).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task ClearAsync(CancellationToken cancellation = default)
    {
        await CallAsync(new BridgeRequest(0, BridgeOperations.ModelClear), null, cancellation).ConfigureAwait(false);
    }

    // The bridge's answer, or the HttpRequestException the API's own client would have thrown.
    private async Task<BridgeResponse> CallAsync(BridgeRequest request, TimeSpan? timeout, CancellationToken cancellation)
    {
        BridgeResponse response;
        try
        {
            response = await connection.CallAsync(request, timeout).WaitAsync(cancellation).ConfigureAwait(false);
        }
        catch (IOException exception)
        {
            throw new HttpRequestException("The bridge cannot be reached.", exception);
        }
        if (response.Error is not string error)
        {
            return response;
        }
        HttpStatusCode? status = error.StartsWith(BridgeServer.ModelErrorPrefix, StringComparison.Ordinal)
            && int.TryParse(error.AsSpan(BridgeServer.ModelErrorPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int code)
            ? (HttpStatusCode)code
            : null;
        throw new HttpRequestException($"The model chat failed: {error}.", null, status);
    }

    private static string Body(BridgeResponse response)
    {
        return response.Answer ?? throw new HttpRequestException("The bridge sent no model chat.");
    }
}
