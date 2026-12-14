using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Files;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>
/// The files of the computer running ClaudeSessions, read from another device through the bridge, so that the
/// same adapters read the same files there. The calls block until the bridge answers; the adapters make them
/// off the interface thread. Deleting is never done from a device. Each file read is remembered as it was, so
/// that the bridge can tell when one of them changes (<see cref="IFileChanges"/>).
/// </summary>
/// <param name="connection">The connection to the bridge.</param>
public sealed class RemoteFileAccess(BridgeConnection connection) : IFileAccess, IFileChanges
{
    // A file not read for this long is no longer watched: the conversation of another tab, say.
    private static readonly TimeSpan Forgotten = TimeSpan.FromMinutes(1);

    // The answer comes from the bridge once the wait has passed; this margin covers the way back.
    private static readonly TimeSpan AnswerMargin = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<string, Seen> _seen = new(StringComparer.Ordinal);
    private TaskCompletionSource _newFile = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _lastChange = DateTimeOffset.UtcNow.UtcTicks;

    /// <inheritdoc />
    public DateTimeOffset LastChange => new(Interlocked.Read(ref _lastChange), TimeSpan.Zero);

    /// <inheritdoc />
    public FileSlice? Read(string path, long offset, int maxLength)
    {
        BridgeResponse response = Call(new BridgeRequest(0, BridgeOperations.Read) { Path = path, Offset = offset, Length = maxLength });
        Note(path, response);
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

    /// <inheritdoc />
    public async Task<FileChange> WaitAsync(TimeSpan wait, CancellationToken cancel)
    {
        DateTimeOffset end = DateTimeOffset.UtcNow + wait;
        while (true)
        {
            // Taken before the files, so that a file read from now on starts the watch again with it.
            TaskCompletionSource newFile = Volatile.Read(ref _newFile);
            WatchedFile[] files = Watched();
            TimeSpan left = end - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                return FileChange.Quiet;
            }
            if (files.Length == 0)
            {
                await Task.WhenAny(newFile.Task, Task.Delay(left, cancel)).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                continue;
            }
            BridgeRequest request = new(0, BridgeOperations.Watch) { Files = files, WaitMilliseconds = (int)left.TotalMilliseconds };
            Task<BridgeResponse> call = connection.CallAsync(request, left + AnswerMargin);
            Task first = await Task.WhenAny(call, newFile.Task).WaitAsync(cancel).ConfigureAwait(false);
            if (first != call)
            {
                // The bridge ends the watch left behind when the next one comes.
                _ = call.ContinueWith(task => task.Exception, TaskScheduler.Default);
                continue;
            }
            BridgeResponse response = await call.ConfigureAwait(false);
            return response.Error is not null ? FileChange.Unsupported
                : response.Changed ? FileChange.Changed
                : FileChange.Quiet;
        }
    }

    private WatchedFile[] Watched()
    {
        DateTimeOffset since = DateTimeOffset.UtcNow - Forgotten;
        foreach ((string path, Seen seen) in _seen)
        {
            if (seen.ReadAt < since)
            {
                _seen.TryRemove(path, out _);
            }
        }
        return [.. _seen
            .OrderByDescending(pair => pair.Value.ReadAt)
            .Take(BridgeServer.MaxWatchedFiles)
            .Select(pair => new WatchedFile(pair.Key, pair.Value.Exists, pair.Value.Size, pair.Value.LastWrite))];
    }

    private void Note(string path, BridgeResponse response)
    {
        if (response.Error is not null)
        {
            return;
        }
        Seen now = new(response.Exists, response.Size, response.LastWrite, DateTimeOffset.UtcNow);
        if (_seen.TryGetValue(path, out Seen? before))
        {
            if (before.Exists != now.Exists || before.Size != now.Size || before.LastWrite != now.LastWrite)
            {
                Interlocked.Exchange(ref _lastChange, now.ReadAt.UtcTicks);
            }
            _seen[path] = now;
            return;
        }
        _seen[path] = now;
        Interlocked.Exchange(ref _newFile, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    private BridgeResponse Call(BridgeRequest request)
    {
        BridgeResponse response = connection.CallAsync(request).GetAwaiter().GetResult();
        return response.Error is null ? response : throw new IOException("The bridge refused the read: " + response.Error);
    }

    private sealed record Seen(bool Exists, long Size, DateTimeOffset LastWrite, DateTimeOffset ReadAt);
}
