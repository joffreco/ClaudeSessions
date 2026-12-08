using System.IO;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Transcripts;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>The commands of Conversations sent to ClaudeSessions from another device, through the bridge.</summary>
/// <param name="connection">The connection to the bridge.</param>
public sealed class RemoteSessionCommands(BridgeConnection connection) : SessionCommandClient
{
    /// <inheritdoc />
    protected override async Task<string?> SendAsync(string request)
    {
        try
        {
            return (await connection.CallAsync(new BridgeRequest(0, BridgeOperations.Command) { Line = request }).ConfigureAwait(false)).Answer;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
