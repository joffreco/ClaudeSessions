using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// The local channel through which Conversations sends its commands to ClaudeSessions: a named pipe of
/// the current user only, carrying the lines of <see cref="SessionCommandProtocol"/>. <see cref="Listen"/>
/// runs in ClaudeSessions and hands each command to its own <see cref="ISessionCommands"/>; the methods
/// of this class send them from Conversations.
/// </summary>
public sealed class SessionCommandPipe : SessionCommandClient, IDisposable
{
    /// <summary>The pipe of the installed apps.</summary>
    public const string DefaultName = "ClaudeSessions.Commands";

    /// <summary>Longest request accepted, in characters; a longer one is dropped unanswered.</summary>
    public const int MaxRequestLength = SessionCommandProtocol.MaxRequestLength;

    private const int MaxInstances = 4;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _name;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Creates the channel.</summary>
    /// <param name="name">The pipe's name; tests give their own.</param>
    public SessionCommandPipe(string name = DefaultName)
    {
        _name = name;
    }

    /// <summary>Answers commands until disposed, one at a time, on a background thread.</summary>
    /// <param name="commands">What carries the commands out.</param>
    public void Listen(ISessionCommands commands)
    {
        Task.Run(() => ListenAsync(commands));
    }

    /// <summary>Stops listening.</summary>
    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    /// <inheritdoc />
    protected override async Task<string?> SendAsync(string request)
    {
        try
        {
            await using NamedPipeClientStream client = new(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using CancellationTokenSource timeout = new(ConnectTimeout + AnswerTimeout);
            await client.ConnectAsync(ConnectTimeout, timeout.Token).ConfigureAwait(false);
            using StreamWriter writer = new(client, Utf8, leaveOpen: true) { AutoFlush = true };
            using StreamReader reader = new(client, Utf8, leaveOpen: true);
            await writer.WriteLineAsync(request.AsMemory(), timeout.Token).ConfigureAwait(false);
            return await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A new instance of the pipe waits as soon as a client connects, so that the next client never finds the
    // pipe missing while the previous command runs; the commands are still carried out one at a time.
    private async Task ListenAsync(ISessionCommands commands)
    {
        // Never disposed: an answer may still release it after the pipe stops, and it holds no handle.
        SemaphoreSlim oneAtATime = new(1, 1);
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new(_name, PipeDirection.InOut, MaxInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Every instance is taken: one is freed when its command ends, and the pipe must outlive the burst.
                await Task.Delay(RetryDelay).ConfigureAwait(false);
                continue;
            }
            try
            {
                await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                if (exception is OperationCanceledException)
                {
                    return;
                }
                continue;
            }
            _ = Task.Run(async () =>
            {
                await using (server.ConfigureAwait(false))
                {
                    await oneAtATime.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        await AnswerAsync(server, commands).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
                    {
                    }
                    finally
                    {
                        oneAtATime.Release();
                    }
                }
            });
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream server, ISessionCommands commands)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(AnswerTimeout);
        using StreamReader reader = new(server, Utf8, leaveOpen: true);
        using StreamWriter writer = new(server, Utf8, leaveOpen: true) { AutoFlush = true };
        string? line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
        if (line is null || await SessionCommandProtocol.AnswerAsync(line, commands).ConfigureAwait(false) is not string answer)
        {
            return;
        }
        await writer.WriteLineAsync(answer.AsMemory(), timeout.Token).ConfigureAwait(false);
    }
}
