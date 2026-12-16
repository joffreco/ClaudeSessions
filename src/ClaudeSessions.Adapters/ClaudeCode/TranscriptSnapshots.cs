using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Adapters.ClaudeCode.Dto;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Adapters.ClaudeCode;

/// <summary>
/// Keeps on disk what was read of each transcript, so that a device reading through the bridge does not fetch
/// a whole transcript again at every start: the next read restores the records and fetches only the bytes added
/// since. One file per transcript, rewritten whole and swapped in at once. A snapshot only serves when the
/// transcript still starts with the same bytes and holds the same bytes just before where the snapshot stopped;
/// anything else, an unreadable or older snapshot included, falls back to a full read. A snapshot not used for
/// <see cref="Expiry"/> is deleted. Next to each snapshot, a small tail holds its last records, which a first view
/// shows at once while the whole is restored.
/// </summary>
public sealed class TranscriptSnapshots
{
    /// <summary>How long a snapshot is kept without its tab being displayed.</summary>
    public static readonly TimeSpan Expiry = TimeSpan.FromDays(7);

    // Bump whenever what is written changes: an older snapshot is then ignored and read again.
    private const int FormatVersion = 6;
    private const string Magic = "CSTS";
    private const string Extension = ".snapshot";
    private const string TailMagic = "CSTL";
    private const string TailExtension = ".tail";

    /// <summary>How many of the last records a tail keeps: several screens of entries.</summary>
    public const int TailRecords = 500;

    // The bytes compared to tell the same transcript: its start, and the end of what the snapshot holds.
    private const int HeadBytes = 4096;
    private const int TailBytes = 1024;

    private readonly string _folder;

    /// <summary>Creates the store and deletes the snapshots expired since the last start.</summary>
    /// <param name="folder">Where the snapshots are kept; a cache folder suits, since every one can be read again.</param>
    /// <param name="now">The current time; the clock by default.</param>
    public TranscriptSnapshots(string folder, DateTimeOffset? now = null)
    {
        _folder = folder;
        Purge(now ?? DateTimeOffset.UtcNow);
    }

    /// <summary>Tells whether a snapshot of a transcript exists, valid or not.</summary>
    internal bool Has(string path)
    {
        return File.Exists(FileOf(path));
    }

    /// <summary>Restores what was read of a transcript, when the file still matches it; marks the snapshot as used.</summary>
    /// <param name="files">Where the transcript is read, to compare its bytes.</param>
    /// <param name="path">The transcript.</param>
    /// <returns>The snapshot, or null when there is none or it no longer matches.</returns>
    internal TranscriptSnapshot? Load(IFileAccess files, string path)
    {
        string file = FileOf(path);
        if (!File.Exists(file))
        {
            return null;
        }
        try
        {
            TranscriptSnapshot? snapshot;
            using (FileStream stream = File.OpenRead(file))
            using (BinaryReader reader = new(stream, Encoding.UTF8))
            {
                snapshot = Read(reader, path);
            }
            if (snapshot is null || !Matches(files, path, snapshot))
            {
                // The tail of a transcript that no longer matches would show what it no longer holds.
                File.Delete(file);
                TryDelete(TailOf(path));
                return null;
            }
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
            return snapshot;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or EndOfStreamException or FormatException or ArgumentException)
        {
            TryDelete(file);
            return null;
        }
    }

    /// <summary>Writes what was read of a transcript; a failure leaves the previous snapshot, or none.</summary>
    /// <param name="files">Where the transcript is read, for the bytes a later load compares.</param>
    /// <param name="path">The transcript.</param>
    /// <param name="snapshot">What was read, up to a line break.</param>
    /// <returns>Whether the snapshot was written.</returns>
    internal bool Save(IFileAccess files, string path, TranscriptSnapshot snapshot)
    {
        string file = FileOf(path);
        string temporary = file + ".tmp";
        try
        {
            if (Fingerprint(files, path, snapshot.Offset) is not (byte[] head, byte[] tail))
            {
                return false;
            }
            Directory.CreateDirectory(_folder);
            using (FileStream stream = File.Create(temporary))
            using (BinaryWriter writer = new(stream, Encoding.UTF8))
            {
                Write(writer, path, snapshot, head, tail);
            }
            File.Move(temporary, file, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            return false;
        }
    }

    /// <summary>Tells whether the tail of a transcript exists, valid or not.</summary>
    internal bool HasTail(string path)
    {
        return File.Exists(TailOf(path));
    }

    /// <summary>
    /// Writes apart the last records of a transcript, which a first view reads at once while the snapshot is
    /// restored; written only after the snapshot, never instead of it. A failure leaves the previous tail, or none.
    /// </summary>
    /// <param name="path">The transcript.</param>
    /// <param name="records">The records read, in file order; only the last <see cref="TailRecords"/> are kept.</param>
    /// <param name="lastWrite">When the transcript was last written, as of that read.</param>
    internal void SaveTail(string path, IReadOnlyList<TranscriptRecord> records, DateTimeOffset? lastWrite)
    {
        string file = TailOf(path);
        string temporary = file + ".tmp";
        try
        {
            Directory.CreateDirectory(_folder);
            using (FileStream stream = File.Create(temporary))
            using (BinaryWriter writer = new(stream, Encoding.UTF8))
            {
                writer.Write(TailMagic);
                writer.Write(FormatVersion);
                writer.Write(path);
                writer.Write(lastWrite.HasValue);
                if (lastWrite is DateTimeOffset written)
                {
                    writer.Write(written.UtcTicks);
                }
                int first = Math.Max(0, records.Count - TailRecords);
                writer.Write(records.Count - first);
                for (int index = first; index < records.Count; index++)
                {
                    WriteRecord(writer, records[index]);
                }
            }
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
        }
    }

    /// <summary>
    /// Reads the last records of a transcript as its last snapshot left them, without reading the transcript: they
    /// may lag behind it, until the whole read follows.
    /// </summary>
    /// <param name="path">The transcript.</param>
    /// <returns>The tail, or null when there is none or it cannot be read.</returns>
    internal TranscriptTail? LoadTail(string path)
    {
        string file = TailOf(path);
        if (!File.Exists(file))
        {
            return null;
        }
        try
        {
            using FileStream stream = File.OpenRead(file);
            using BinaryReader reader = new(stream, Encoding.UTF8);
            if (reader.ReadString() != TailMagic || reader.ReadInt32() != FormatVersion || reader.ReadString() != path)
            {
                return null;
            }
            DateTimeOffset? lastWrite = reader.ReadBoolean() ? new DateTimeOffset(reader.ReadInt64(), TimeSpan.Zero) : null;
            int count = reader.ReadInt32();
            List<TranscriptRecord> records = new(count);
            for (int index = 0; index < count; index++)
            {
                records.Add(ReadRecord(reader));
            }
            return new TranscriptTail(records, lastWrite);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or EndOfStreamException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private void Purge(DateTimeOffset now)
    {
        try
        {
            if (!Directory.Exists(_folder))
            {
                return;
            }
            foreach (string file in Directory.EnumerateFiles(_folder))
            {
                bool leftover = file.EndsWith(".tmp", StringComparison.Ordinal);
                if (leftover || now.UtcDateTime - File.GetLastWriteTimeUtc(file) > Expiry)
                {
                    TryDelete(file);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Named after the transcript's path, which also tells one computer from another.
    private string FileOf(string path)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(path));
        return Path.Combine(_folder, Convert.ToHexString(hash, 0, 16) + Extension);
    }

    private string TailOf(string path)
    {
        return Path.ChangeExtension(FileOf(path), TailExtension);
    }

    private static bool Matches(IFileAccess files, string path, TranscriptSnapshot snapshot)
    {
        return Fingerprint(files, path, snapshot.Offset) is (byte[] head, byte[] tail)
            && head.AsSpan().SequenceEqual(snapshot.Head)
            && tail.AsSpan().SequenceEqual(snapshot.Tail);
    }

    // Hashes of the transcript's first bytes and of the bytes just before offset, which must end a line; null
    // when the file is gone, shorter, or does not break a line there.
    private static (byte[] Head, byte[] Tail)? Fingerprint(IFileAccess files, string path, long offset)
    {
        if (offset <= 0)
        {
            return null;
        }
        FileSlice? head = files.Read(path, 0, (int)Math.Min(HeadBytes, offset));
        long tailStart = Math.Max(0, offset - TailBytes);
        FileSlice? tail = files.Read(path, tailStart, (int)(offset - tailStart));
        if (head is null || tail is null || tail.Size < offset || tail.Data.Length != offset - tailStart || tail.Data[^1] != '\n')
        {
            return null;
        }
        return (SHA256.HashData(head.Data), SHA256.HashData(tail.Data));
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void Write(BinaryWriter writer, string path, TranscriptSnapshot snapshot, byte[] head, byte[] tail)
    {
        writer.Write(Magic);
        writer.Write(FormatVersion);
        writer.Write(path);
        writer.Write(snapshot.Offset);
        writer.Write(snapshot.Version);
        writer.Write(snapshot.ContinuedIn?.ToString() ?? "");
        writer.Write(head);
        writer.Write(tail);
        writer.Write(snapshot.Records.Count);
        foreach (TranscriptRecord record in snapshot.Records)
        {
            WriteRecord(writer, record);
        }
    }

    private static TranscriptSnapshot? Read(BinaryReader reader, string path)
    {
        if (reader.ReadString() != Magic || reader.ReadInt32() != FormatVersion || reader.ReadString() != path)
        {
            return null;
        }
        long offset = reader.ReadInt64();
        long version = reader.ReadInt64();
        SessionId? continuedIn = SessionId.TryParse(reader.ReadString(), out SessionId next) ? next : null;
        byte[] head = reader.ReadBytes(32);
        byte[] tail = reader.ReadBytes(32);
        int count = reader.ReadInt32();
        List<TranscriptRecord> records = new(count);
        for (int index = 0; index < count; index++)
        {
            records.Add(ReadRecord(reader));
        }
        return new TranscriptSnapshot(offset, version, continuedIn, records, head, tail);
    }

    private static void WriteRecord(BinaryWriter writer, TranscriptRecord record)
    {
        writer.Write(record.Kind);
        writer.Write(record.Uuid);
        WriteOptional(writer, record.ParentUuid);
        WriteOptional(writer, record.LogicalParentUuid);
        writer.Write(record.IsSidechain);
        writer.Write(record.IsMeta);
        writer.Write(record.IsCompactSummary);
        writer.Write(record.Subtype);
        WriteOptional(writer, record.MessageId);
        writer.Write(record.Timestamp.HasValue);
        if (record.Timestamp is DateTimeOffset timestamp)
        {
            writer.Write(timestamp.UtcTicks);
            writer.Write((short)timestamp.Offset.TotalMinutes);
        }
        WriteOptional(writer, record.Text);
        writer.Write(record.Blocks.Count);
        foreach (TranscriptBlock block in record.Blocks)
        {
            writer.Write(block.Type);
            writer.Write(block.Text);
            writer.Write(block.ToolUseId);
            writer.Write(block.Name);
            writer.Write(block.Input);
            writer.Write(block.IsError);
            writer.Write(block.Size is not null);
            if (block.Size is ResultSize size)
            {
                writer.Write(size.Lines);
                writer.Write(size.Characters);
                writer.Write(size.Images);
            }
            writer.Write(block.InputLength);
        }
        writer.Write(record.AttachmentType);
        WriteList(writer, record.SkillNames);
        writer.Write(record.IsInitialListing);
        writer.Write(record.Patch?.Count ?? -1);
        foreach (DiffHunk hunk in record.Patch ?? [])
        {
            writer.Write(hunk.OldStart);
            writer.Write(hunk.NewStart);
            WriteList(writer, hunk.Lines);
        }
        writer.Write(record.StopReason);
        writer.Write(record.OutputTokens);
        writer.Write(record.DurationMs.HasValue);
        if (record.DurationMs is long duration)
        {
            writer.Write(duration);
        }
        WriteOptional(writer, record.AgentId);
        writer.Write(record.AgentInBackground);
        writer.Write(record.ContextTokens);
    }

    private static TranscriptRecord ReadRecord(BinaryReader reader)
    {
        string kind = reader.ReadString();
        string uuid = reader.ReadString();
        string? parentUuid = ReadOptional(reader);
        string? logicalParentUuid = ReadOptional(reader);
        bool isSidechain = reader.ReadBoolean();
        bool isMeta = reader.ReadBoolean();
        bool isCompactSummary = reader.ReadBoolean();
        string subtype = reader.ReadString();
        string? messageId = ReadOptional(reader);
        DateTimeOffset? timestamp = null;
        if (reader.ReadBoolean())
        {
            long ticks = reader.ReadInt64();
            TimeSpan offset = TimeSpan.FromMinutes(reader.ReadInt16());
            timestamp = new DateTimeOffset(ticks, TimeSpan.Zero).ToOffset(offset);
        }
        string? text = ReadOptional(reader);
        int blockCount = reader.ReadInt32();
        List<TranscriptBlock> blocks = new(blockCount);
        for (int index = 0; index < blockCount; index++)
        {
            TranscriptBlock block = new(reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadBoolean());
            block = reader.ReadBoolean() ? block with { Size = new ResultSize(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()) } : block;
            blocks.Add(block with { InputLength = reader.ReadInt32() });
        }
        string attachmentType = reader.ReadString();
        IReadOnlyList<string>? skillNames = ReadList(reader);
        bool isInitialListing = reader.ReadBoolean();
        int hunkCount = reader.ReadInt32();
        List<DiffHunk>? patch = hunkCount < 0 ? null : new(hunkCount);
        for (int index = 0; index < hunkCount; index++)
        {
            patch!.Add(new DiffHunk(reader.ReadInt32(), reader.ReadInt32(), ReadList(reader) ?? []));
        }
        string stopReason = reader.ReadString();
        int outputTokens = reader.ReadInt32();
        long? durationMs = reader.ReadBoolean() ? reader.ReadInt64() : null;
        string? agentId = ReadOptional(reader);
        bool agentInBackground = reader.ReadBoolean();
        int contextTokens = reader.ReadInt32();
        return new TranscriptRecord(kind, uuid, parentUuid, logicalParentUuid, isSidechain, isMeta, isCompactSummary, subtype, messageId, timestamp, text, blocks,
            attachmentType, skillNames, isInitialListing, patch, stopReason, outputTokens, durationMs, agentId, agentInBackground, contextTokens);
    }

    private static void WriteOptional(BinaryWriter writer, string? value)
    {
        writer.Write(value is not null);
        if (value is not null)
        {
            writer.Write(value);
        }
    }

    private static string? ReadOptional(BinaryReader reader)
    {
        return reader.ReadBoolean() ? reader.ReadString() : null;
    }

    private static void WriteList(BinaryWriter writer, IReadOnlyList<string>? values)
    {
        writer.Write(values?.Count ?? -1);
        foreach (string value in values ?? [])
        {
            writer.Write(value);
        }
    }

    private static List<string>? ReadList(BinaryReader reader)
    {
        int count = reader.ReadInt32();
        if (count < 0)
        {
            return null;
        }
        List<string> values = new(count);
        for (int index = 0; index < count; index++)
        {
            values.Add(reader.ReadString());
        }
        return values;
    }
}

/// <summary>What was read of a transcript, as a snapshot keeps it.</summary>
/// <param name="Offset">Where the reading stopped, just after a line break.</param>
/// <param name="Version">How many lines were read in all.</param>
/// <param name="ContinuedIn">The session the transcript continues in, when its last line said so.</param>
/// <param name="Records">The message lines read, in file order.</param>
/// <param name="Head">The hash of the transcript's first bytes; empty when saving.</param>
/// <param name="Tail">The hash of the bytes just before <paramref name="Offset"/>; empty when saving.</param>
internal sealed record TranscriptSnapshot(long Offset, long Version, SessionId? ContinuedIn, IReadOnlyList<TranscriptRecord> Records, byte[] Head, byte[] Tail);

/// <summary>The last records of a transcript, kept apart from its snapshot for a quick first view.</summary>
/// <param name="Records">The last message lines read, in file order.</param>
/// <param name="LastWrite">When the transcript was last written, as of that read.</param>
internal sealed record TranscriptTail(IReadOnlyList<TranscriptRecord> Records, DateTimeOffset? LastWrite);
