using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Adapters.ModelChat;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>
/// The bridge that lets another device follow and drive the sessions, run inside ClaudeSessions: a TCP port
/// where each connection is TLS with a certificate required on both sides, both signed by the user's own
/// authority (<see cref="BridgeCertificates"/>). Over it, a device reads, never writes, the files listed by
/// <see cref="BridgeRoots"/>, sends the commands of <see cref="SessionCommandProtocol"/> and saves the images of
/// its messages in <see cref="BridgeImages"/>, under names the bridge chooses, and relays the three calls of the
/// model chat (<see cref="IModelChat"/>) when one is given; everything else is refused. The requests of a connection may overlap: each answer repeats its request's identifier.
/// </summary>
public sealed class BridgeServer : IDisposable
{
    /// <summary>Most bytes one read returns.</summary>
    public const int MaxReadBytes = 4 * 1024 * 1024;

    /// <summary>Most connections at once.</summary>
    public const int MaxConnections = 8;

    /// <summary>Failed handshakes from one address after which it is turned away for <see cref="BanDuration"/>.</summary>
    public const int MaxFailures = 5;

    /// <summary>Largest image a device may save.</summary>
    public const int MaxImageBytes = 20 * 1024 * 1024;

    /// <summary>The error of a model chat call the API refused, followed by its HTTP status, such as <c>model-409</c> while the model answers.</summary>
    public const string ModelErrorPrefix = "model-";

    /// <summary>The error of a model chat call when the API cannot be reached or does not answer in time.</summary>
    public const string ModelUnreachable = "model-unreachable";

    private const int MaxRequestsInFlight = 16;

    // The images Claude Code reads, and that ImagePrompt.SameMessage recognizes as image paths in a message.
    private static readonly string[] ImageExtensions = ["png", "jpg", "jpeg", "gif", "webp", "bmp"];

    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan BanDuration = TimeSpan.FromMinutes(15);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly BridgeCertificates _certificates;
    private readonly BridgeRoots _roots;
    private readonly ISessionCommands _commands;
    private readonly IFileAccess _files;
    private readonly BridgeImages? _images;
    private readonly IModelChat? _modelChat;
    private readonly ConcurrentDictionary<IPAddress, Failures> _failures = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _connections = new(MaxConnections, MaxConnections);
    private TcpListener? _listener;

    /// <summary>Creates the bridge; nothing listens until <see cref="Start"/>.</summary>
    /// <param name="certificates">The bridge's certificate and the authority.</param>
    /// <param name="roots">The files a device may read.</param>
    /// <param name="commands">What carries the commands out.</param>
    /// <param name="files">Where the files are read; the files of this computer by default.</param>
    /// <param name="images">Where the images sent with a message are saved; none are taken without it.</param>
    /// <param name="modelChat">The model chat the device may use; its calls are refused without it.</param>
    public BridgeServer(BridgeCertificates certificates, BridgeRoots roots, ISessionCommands commands, IFileAccess? files = null, BridgeImages? images = null, IModelChat? modelChat = null)
    {
        _certificates = certificates;
        _roots = roots;
        _commands = commands;
        _files = files ?? LocalFileAccess.Instance;
        _images = images;
        _modelChat = modelChat;
    }

    /// <summary>Gets the port listened on, once started.</summary>
    public int Port { get; private set; }

    /// <summary>Starts listening, on a background thread.</summary>
    /// <param name="port">The TCP port; 0 lets the system choose.</param>
    /// <param name="address">The address; every IPv4 and IPv6 address of the computer by default.</param>
    public void Start(int port, IPAddress? address = null)
    {
        TcpListener listener = new(address ?? IPAddress.IPv6Any, port);
        if (address is null)
        {
            listener.Server.DualMode = true;
        }
        listener.Start();
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task.Run(() => AcceptAsync(listener));
    }

    /// <summary>Stops listening and ends the connections.</summary>
    public void Dispose()
    {
        _stop.Cancel();
        _listener?.Stop();
        _connections.Dispose();
        _stop.Dispose();
    }

    private async Task AcceptAsync(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            IPAddress address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
            if (IsBanned(address) || !_connections.Wait(0))
            {
                client.Dispose();
                continue;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    await ServeAsync(client, address).ConfigureAwait(false);
                }
                finally
                {
                    client.Dispose();
                    ReleaseConnection();
                }
            });
        }
    }

    private void ReleaseConnection()
    {
        try
        {
            _connections.Release();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task ServeAsync(TcpClient client, IPAddress address)
    {
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        await using SslStream tls = new(client.GetStream(), leaveInnerStreamOpen: false);
        try
        {
            using CancellationTokenSource handshake = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            handshake.CancelAfter(HandshakeTimeout);
            await tls.AuthenticateAsServerAsync(ServerOptions(), handshake.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is AuthenticationException or IOException or OperationCanceledException)
        {
            Fail(address);
            return;
        }
        _failures.TryRemove(address, out _);
        try
        {
            await AnswerAsync(tls).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException or JsonException)
        {
        }
    }

    private SslServerAuthenticationOptions ServerOptions()
    {
        X509Certificate2 authority = _certificates.Authority;
        return new SslServerAuthenticationOptions
        {
            ServerCertificate = _certificates.Server,
            ClientCertificateRequired = true,
            RemoteCertificateValidationCallback = (_, certificate, _, _) => BridgeCertificates.IsIssuedBy(certificate, authority),
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
        };
    }

    private async Task AnswerAsync(SslStream tls)
    {
        using StreamReader reader = new(tls, Utf8, leaveOpen: true);
        await using StreamWriter writer = new(tls, Utf8, leaveOpen: true);
        using SemaphoreSlim writing = new(1, 1);
        using SemaphoreSlim inFlight = new(MaxRequestsInFlight, MaxRequestsInFlight);
        while (await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false) is string line)
        {
            BridgeRequest? request = JsonSerializer.Deserialize<BridgeRequest>(line);
            if (request is null)
            {
                continue;
            }
            await inFlight.WaitAsync(_stop.Token).ConfigureAwait(false);
            _ = Task.Run(async () =>
            {
                try
                {
                    string answer = JsonSerializer.Serialize(await HandleAsync(request).ConfigureAwait(false));
                    await writing.WaitAsync(_stop.Token).ConfigureAwait(false);
                    try
                    {
                        await writer.WriteLineAsync(answer.AsMemory(), _stop.Token).ConfigureAwait(false);
                        await writer.FlushAsync(_stop.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        writing.Release();
                    }
                }
                catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
                {
                }
                finally
                {
                    ReleaseQuietly(inFlight);
                }
            });
        }
    }

    private static void ReleaseQuietly(SemaphoreSlim semaphore)
    {
        try
        {
            semaphore.Release();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task<BridgeResponse> HandleAsync(BridgeRequest request)
    {
        BridgeResponse refused = new(request.Id) { Error = "refused" };
        try
        {
            switch (request.Operation)
            {
                case BridgeOperations.Hello:
                    return new BridgeResponse(request.Id) { Roots = _roots };
                case BridgeOperations.Read when request.Path is string path && IsReadable(path):
                    return Read(request.Id, path, request.Offset, request.Length);
                case BridgeOperations.Find when request.Directory is string directory && request.Name is string name && SamePath(directory, _roots.Projects):
                    string? found = _files.Find(directory, name);
                    return new BridgeResponse(request.Id) { Path = found is not null && IsReadable(found) ? found : null };
                case BridgeOperations.Command when request.Line is string line:
                    return new BridgeResponse(request.Id) { Answer = await SessionCommandProtocol.AnswerAsync(line, _commands).ConfigureAwait(false) };
                case BridgeOperations.Image when _images is BridgeImages images && request.Data is { Length: > 0 and <= MaxImageBytes } data
                    && request.Name?.TrimStart('.').ToLowerInvariant() is string extension && ImageExtensions.Contains(extension):
                    return new BridgeResponse(request.Id) { Path = new LocalImageDrop(images).Save(data, extension) };
                case BridgeOperations.ModelRead when _modelChat is IModelChat chat:
                    return new BridgeResponse(request.Id) { Answer = await chat.ReadAsync(request.After, request.Wait, _stop.Token).ConfigureAwait(false) };
                case BridgeOperations.ModelSend when _modelChat is IModelChat chat && !string.IsNullOrWhiteSpace(request.Text):
                    return new BridgeResponse(request.Id) { Answer = await chat.SendAsync(request.Text, _stop.Token).ConfigureAwait(false) };
                case BridgeOperations.ModelClear when _modelChat is IModelChat chat:
                    await chat.ClearAsync(_stop.Token).ConfigureAwait(false);
                    return new BridgeResponse(request.Id);
                default:
                    return refused;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new BridgeResponse(request.Id) { Error = exception.GetType().Name };
        }
        catch (HttpRequestException exception)
        {
            return new BridgeResponse(request.Id) { Error = exception.StatusCode is HttpStatusCode status ? ModelErrorPrefix + (int)status : ModelUnreachable };
        }
        catch (OperationCanceledException) when (!_stop.IsCancellationRequested)
        {
            return new BridgeResponse(request.Id) { Error = ModelUnreachable };
        }
    }

    private BridgeResponse Read(long id, string path, long offset, int length)
    {
        FileSlice? slice = _files.Read(path, offset, Math.Clamp(length, 0, MaxReadBytes));
        return slice is null
            ? new BridgeResponse(id) { Exists = false }
            : new BridgeResponse(id) { Exists = true, Offset = slice.Offset, Size = slice.Size, LastWrite = slice.LastWrite, Data = slice.Data };
    }

    private bool IsReadable(string path)
    {
        return SamePath(path, _roots.Workspace) || SamePath(path, _roots.TabStates) || IsUnder(path, _roots.Projects) || IsUnder(path, _roots.StatusLines) || IsUnder(path, _roots.SessionRecords);
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool SamePath(string path, string other)
    {
        return string.Equals(Path.GetFullPath(path), Path.GetFullPath(other), PathComparison);
    }

    private static bool IsUnder(string path, string root)
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(folder, PathComparison);
    }

    private bool IsBanned(IPAddress address)
    {
        return _failures.TryGetValue(address, out Failures? failures) && failures.Count >= MaxFailures && DateTimeOffset.UtcNow - failures.Last < BanDuration;
    }

    private void Fail(IPAddress address)
    {
        _failures.AddOrUpdate(
            address,
            _ => new Failures(1, DateTimeOffset.UtcNow),
            (_, known) => new Failures(DateTimeOffset.UtcNow - known.Last < BanDuration ? known.Count + 1 : 1, DateTimeOffset.UtcNow));
    }

    private sealed record Failures(int Count, DateTimeOffset Last);
}
