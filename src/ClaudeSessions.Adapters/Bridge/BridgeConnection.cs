using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>
/// The device's side of the bridge: one TLS connection to <see cref="BridgeServer"/>, opened at the first
/// request and opened again after a failure, over which requests overlap. A request that cannot get through
/// throws <see cref="IOException"/>, as a failed file access does.
/// </summary>
public sealed class BridgeConnection : IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _host;
    private readonly int _port;
    private readonly X509Certificate2 _device;
    private readonly X509Certificate2 _authority;
    private readonly SemaphoreSlim _connecting = new(1, 1);
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<BridgeResponse>> _pending = new();
    private Link? _link;
    private long _lastId;
    private bool _disposed;

    /// <summary>Creates the connection; nothing is opened yet.</summary>
    /// <param name="host">The computer running ClaudeSessions: a name or an address.</param>
    /// <param name="port">The bridge's port.</param>
    /// <param name="device">The device's certificate, with its key.</param>
    /// <param name="authority">The authority that signed the bridge's certificate.</param>
    public BridgeConnection(string host, int port, X509Certificate2 device, X509Certificate2 authority)
    {
        _host = host;
        _port = port;
        _device = device;
        _authority = authority;
    }

    /// <summary>Gets how long a request may wait for its answer.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Asks the bridge which files it lets the device read.</summary>
    /// <returns>The roots.</returns>
    /// <exception cref="IOException">The bridge cannot be reached.</exception>
    public async Task<BridgeRoots> HelloAsync()
    {
        BridgeResponse response = await CallAsync(new BridgeRequest(0, BridgeOperations.Hello)).ConfigureAwait(false);
        return response.Roots ?? throw new IOException("The bridge sent no roots.");
    }

    /// <summary>Closes the connection.</summary>
    public void Dispose()
    {
        _disposed = true;
        Drop(_link);
        _connecting.Dispose();
        _writing.Dispose();
    }

    /// <summary>Sends a request and waits for its answer.</summary>
    /// <param name="request">The request; its identifier is replaced.</param>
    /// <param name="timeout">How long to wait for the answer; <see cref="Timeout"/> by default.</param>
    /// <returns>The answer, which may carry an error.</returns>
    /// <exception cref="IOException">The bridge cannot be reached or did not answer in time.</exception>
    internal async Task<BridgeResponse> CallAsync(BridgeRequest request, TimeSpan? timeout = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        long id = Interlocked.Increment(ref _lastId);
        TaskCompletionSource<BridgeResponse> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        Link? link = null;
        try
        {
            link = await ConnectedAsync().ConfigureAwait(false);
            string line = JsonSerializer.Serialize(request with { Id = id });
            await _writing.WaitAsync().ConfigureAwait(false);
            try
            {
                await link.Writer.WriteLineAsync(line.AsMemory()).ConfigureAwait(false);
                await link.Writer.FlushAsync().ConfigureAwait(false);
            }
            finally
            {
                _writing.Release();
            }
            return await answer.Task.WaitAsync(timeout ?? Timeout).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is SocketException or AuthenticationException or TimeoutException or OperationCanceledException or ObjectDisposedException or IOException)
        {
            Drop(link);
            throw exception as IOException ?? new IOException("The bridge cannot be reached.", exception);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    private async Task<Link> ConnectedAsync()
    {
        await _connecting.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_link is Link open)
            {
                return open;
            }
            TcpClient client = new();
            try
            {
                using CancellationTokenSource timeout = new(ConnectTimeout);
                await client.ConnectAsync(_host, _port, timeout.Token).ConfigureAwait(false);
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                SslStream tls = new(client.GetStream(), leaveInnerStreamOpen: false);
                await tls.AuthenticateAsClientAsync(ClientOptions(), timeout.Token).ConfigureAwait(false);
                Link link = new(client, tls);
                _link = link;
                _ = Task.Run(() => ReadAsync(link));
                return link;
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }
        finally
        {
            _connecting.Release();
        }
    }

    private SslClientAuthenticationOptions ClientOptions()
    {
        X509Certificate2 authority = _authority;
        X509Certificate2 device = _device;
        return new SslClientAuthenticationOptions
        {
            // The bridge is reached by address, so its name is not checked; its authority is.
            TargetHost = "claude-sessions-bridge",
            ClientCertificates = [device],
            LocalCertificateSelectionCallback = (_, _, _, _, _) => device,
            RemoteCertificateValidationCallback = (_, certificate, _, _) => BridgeCertificates.IsIssuedBy(certificate, authority),
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
        };
    }

    private async Task ReadAsync(Link link)
    {
        try
        {
            while (await link.Reader.ReadLineAsync().ConfigureAwait(false) is string line)
            {
                if (JsonSerializer.Deserialize<BridgeResponse>(line) is BridgeResponse response && _pending.TryRemove(response.Id, out TaskCompletionSource<BridgeResponse>? answer))
                {
                    answer.TrySetResult(response);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or JsonException or OperationCanceledException)
        {
        }
        Drop(link);
    }

    // Closes a broken link and fails the requests waiting on it; the next request opens a new one.
    private void Drop(Link? link)
    {
        if (link is null)
        {
            return;
        }
        if (Interlocked.CompareExchange(ref _link, null, link) == link || _disposed)
        {
            foreach (long id in _pending.Keys)
            {
                if (_pending.TryRemove(id, out TaskCompletionSource<BridgeResponse>? answer))
                {
                    answer.TrySetException(new IOException("The connection to the bridge was lost."));
                }
            }
        }
        link.Dispose();
    }

    private sealed class Link : IDisposable
    {
        private readonly TcpClient _client;
        private readonly SslStream _tls;

        public Link(TcpClient client, SslStream tls)
        {
            _client = client;
            _tls = tls;
            Reader = new StreamReader(tls, Utf8, leaveOpen: true);
            Writer = new StreamWriter(tls, Utf8, leaveOpen: true);
        }

        public StreamReader Reader { get; }

        public StreamWriter Writer { get; }

        public void Dispose()
        {
            Reader.Dispose();
            try
            {
                Writer.Dispose();
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
            }
            _tls.Dispose();
            _client.Dispose();
        }
    }
}
