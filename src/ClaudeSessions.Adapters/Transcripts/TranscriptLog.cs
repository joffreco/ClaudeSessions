using System;
using System.Collections.Generic;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Adapters.Transcripts.Dto;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// The message lines of one transcript file, read incrementally: Claude Code only appends to a
/// transcript, so each refresh reads the bytes added since the last one. A line still being
/// written, without its line break, waits for the next refresh.
/// </summary>
internal sealed class TranscriptLog
{
    // Most bytes asked for in one read.
    private const int ChunkBytes = 4 * 1024 * 1024;

    private readonly List<TranscriptRecord> _records = [];
    private readonly IFileAccess _files;
    private readonly long _tailBytes;
    private readonly int _maxRecords;
    private long _offset;

    /// <summary>Creates the log of a file; nothing is read yet.</summary>
    /// <param name="files">Where the file is read.</param>
    /// <param name="path">The transcript file.</param>
    /// <param name="tailBytes">When above 0, the first refresh reads only the last bytes of the file, from the first line that starts in them.</param>
    /// <param name="maxRecords">Most lines kept; the oldest are dropped beyond.</param>
    /// <param name="snapshots">Where what was read is kept between starts, for a whole read only; none by default.</param>
    public TranscriptLog(IFileAccess files, string path, long tailBytes = 0, int maxRecords = int.MaxValue, TranscriptSnapshots? snapshots = null)
    {
        _files = files;
        Path = path;
        _tailBytes = tailBytes;
        _maxRecords = maxRecords;
        _snapshots = tailBytes > 0 ? null : snapshots;
        _savedAt = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    // A snapshot is written once this much was read since the last one, or after a while when anything was.
    private const long SaveEveryBytes = 1024 * 1024;
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(5);

    private readonly TranscriptSnapshots? _snapshots;
    private bool _restoreTried;
    private long _savedOffset;
    private long _savedAt;

    /// <summary>
    /// Writes a snapshot of what was read, when anything was since the last one, then its tail for a quick first
    /// view; a tail is also written for a snapshot older than tails.
    /// </summary>
    public void Persist()
    {
        if (_snapshots is null || _offset == 0)
        {
            return;
        }
        if (_offset > _savedOffset)
        {
            // Not tried again before more was read, as before tails; a failed snapshot gets no tail.
            bool saved = _snapshots.Save(_files, Path, new TranscriptSnapshot(_offset, Version, ContinuedIn, _records, [], []));
            _savedOffset = _offset;
            _savedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!saved)
            {
                return;
            }
        }
        else if (_snapshots.HasTail(Path) || !_snapshots.Has(Path))
        {
            return;
        }
        _snapshots.SaveTail(Path, _records, LastWrite);
    }

    // The first time, picks up where a snapshot left off, so that only the bytes added since are read.
    private void Restore()
    {
        if (_snapshots is null || _restoreTried || _offset != 0)
        {
            return;
        }
        _restoreTried = true;
        if (_snapshots.Load(_files, Path) is TranscriptSnapshot snapshot)
        {
            _records.AddRange(snapshot.Records);
            _offset = _savedOffset = snapshot.Offset;
            Version = snapshot.Version;
            ContinuedIn = snapshot.ContinuedIn;
            Console.WriteLine($"[measure] {System.IO.Path.GetFileName(Path)}: {snapshot.Records.Count} records restored up to {snapshot.Offset / 1_000_000.0:F1} MB");
        }
    }

    private void SaveWhenDue()
    {
        if (_offset - _savedOffset >= SaveEveryBytes
            || (_offset > _savedOffset && System.Diagnostics.Stopwatch.GetElapsedTime(_savedAt) >= SaveEvery))
        {
            Persist();
        }
    }

    /// <summary>Gets the transcript file.</summary>
    public string Path { get; }

    /// <summary>Gets the message lines read so far, in file order.</summary>
    public IReadOnlyList<TranscriptRecord> Records => _records;

    /// <summary>Gets how many lines were read in all, the dropped ones included; it grows whenever lines are added.</summary>
    public long Version { get; private set; }

    /// <summary>Gets when the file was last written, as of the last refresh.</summary>
    public DateTimeOffset? LastWrite { get; private set; }

    /// <summary>Gets the session this transcript continues in, once its last line says so; null otherwise.</summary>
    public SessionId? ContinuedIn { get; private set; }

    /// <summary>
    /// Gets when the last message still waiting in Claude Code's queue was queued, as the lines read so far tell; null when
    /// none waits. Not kept in a snapshot: a log restored from one knows of no queue until the next change of it.
    /// </summary>
    public DateTimeOffset? QueuedSince { get; private set; }

    private int _queued;

    /// <summary>Reads what was added to the file since the last refresh.</summary>
    /// <returns>False when the file no longer exists.</returns>
    public bool Refresh()
    {
        // TEMPORARY measure of the first reads, logged to logcat under DOTNET on Android.
        long measureStart = System.Diagnostics.Stopwatch.GetTimestamp();
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1);
        long before = Version;
        long offsetBefore = _offset;
        try
        {
            Restore();
            offsetBefore = _offset;
            before = Version;
            bool exists = RefreshCore();
            if (exists)
            {
                SaveWhenDue();
            }
            return exists;
        }
        finally
        {
            if (Version - before > 500)
            {
                Console.WriteLine($"[measure] {System.IO.Path.GetFileName(Path)}: {Version - before} records from {(_offset - offsetBefore) / 1_000_000.0:F1} MB in {System.Diagnostics.Stopwatch.GetElapsedTime(measureStart).TotalMilliseconds:F0} ms (read {_measuredRead.TotalMilliseconds:F0} ms, parse {_measuredParse.TotalMilliseconds:F0} ms), GC gen0 +{GC.CollectionCount(0) - gen0} gen1 +{GC.CollectionCount(1) - gen1}, heap {GC.GetTotalMemory(false) / 1_000_000} MB");
            }
            _measuredRead = _measuredParse = TimeSpan.Zero;
        }
    }

    private TimeSpan _measuredRead;
    private TimeSpan _measuredParse;

    // Reads from where the last refresh stopped to the end of the file as it is now, one chunk at a time: each
    // chunk's complete lines are parsed at once and only the line it cuts is carried to the next one, so a large
    // file never sits whole in memory.
    private bool RefreshCore()
    {
        FileSlice? slice = Read(Start(), ChunkBytes);
        if (slice is null)
        {
            return false;
        }
        if (slice.Size < _offset)
        {
            // Shorter than what was read: the file was replaced, start over.
            _records.Clear();
            _offset = _savedOffset = 0;
            ContinuedIn = null;
            _queued = 0;
            QueuedSince = null;
            Version++;
            slice = Read(Start(), ChunkBytes);
            if (slice is null)
            {
                return false;
            }
        }
        LastWrite = slice.LastWrite;
        long end = slice.Size;
        // A tail that does not start the file starts inside a line, dropped up to its line break.
        bool skipFirstLine = _offset == 0 && slice.Offset > 0;
        byte[] carry = [];
        long dataStart = slice.Offset;
        while (slice is { Data.Length: > 0 })
        {
            byte[] data = carry.Length == 0 ? slice.Data : [.. carry, .. slice.Data];
            int start = 0;
            if (skipFirstLine)
            {
                start = Array.IndexOf(data, (byte)'\n') + 1;
                skipFirstLine = start == 0;
            }
            int consumed = start;
            if (!skipFirstLine)
            {
                long parsing = System.Diagnostics.Stopwatch.GetTimestamp();
                consumed = ReadLines(data, start);
                _measuredParse += System.Diagnostics.Stopwatch.GetElapsedTime(parsing);
                _offset = dataStart + consumed;
            }
            long next = dataStart + data.Length;
            carry = skipFirstLine ? [] : data[consumed..];
            dataStart += skipFirstLine ? data.Length : consumed;
            if (next >= end)
            {
                break;
            }
            slice = Read(next, (int)Math.Min(ChunkBytes, end - next));
        }
        if (_records.Count > _maxRecords)
        {
            _records.RemoveRange(0, _records.Count - _maxRecords);
        }
        return true;
    }

    private FileSlice? Read(long from, int length)
    {
        long reading = System.Diagnostics.Stopwatch.GetTimestamp();
        FileSlice? slice = _files.Read(Path, from, length);
        _measuredRead += System.Diagnostics.Stopwatch.GetElapsedTime(reading);
        return slice;
    }

    // Where the next read starts: after what was read, or the tail of the file the first time.
    private long Start()
    {
        return _offset == 0 && _tailBytes > 0 ? -_tailBytes : _offset;
    }


    // A tail read may start after an enqueue or before a dequeue it never saw: the count never goes below none.
    private void Apply(QueueOperation operation)
    {
        switch (operation.Operation)
        {
            case QueueOperation.Enqueue:
                _queued++;
                QueuedSince = operation.Timestamp ?? QueuedSince ?? LastWrite;
                break;
            case QueueOperation.Dequeue or QueueOperation.Remove:
                _queued = Math.Max(0, _queued - 1);
                break;
            case QueueOperation.PopAll:
                _queued = 0;
                break;
        }
        if (_queued == 0)
        {
            QueuedSince = null;
        }
    }

    // Parses every complete line from start and returns how many bytes were consumed, start included.
    private int ReadLines(byte[] bytes, int start)
    {
        for (int index = Array.IndexOf(bytes, (byte)'\n', start); index >= 0; index = Array.IndexOf(bytes, (byte)'\n', start))
        {
            int length = index - start;
            if (length > 0 && bytes[index - 1] == '\r')
            {
                length--;
            }
            if (length > 0 && TranscriptLineParser.Parse(bytes.AsMemory(start, length)) is { } record)
            {
                _records.Add(record);
                Version++;
            }
            else if (length > 0 && TranscriptLineParser.Queue(bytes.AsMemory(start, length)) is { } operation)
            {
                Apply(operation);
            }
            else if (length > 0 && SessionId.TryParse(TranscriptLineParser.ContinuedIn(bytes.AsMemory(start, length)), out SessionId continued))
            {
                ContinuedIn = continued;
            }
            start = index + 1;
        }
        return start;
    }
}
