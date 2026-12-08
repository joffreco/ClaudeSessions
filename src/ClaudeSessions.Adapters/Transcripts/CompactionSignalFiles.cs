using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// The compactions under way, next to the hook records: the hook's <c>PreCompact</c> writes
/// <c>&lt;tab_id&gt;.compacting</c> (<c>{trigger, session_id, started_at}</c>), and its <c>PostCompact</c> removes it.
/// Read on this computer or through the bridge.
/// </summary>
public sealed class CompactionSignalFiles : ICompactionSignals
{
    /// <summary>Largest signal read, in bytes; the hook writes well under a hundred.</summary>
    public const int MaxSignalBytes = 4096;

    private const string Suffix = ".compacting";
    private const string AutomaticTrigger = "auto";

    private readonly string _directory;
    private readonly IFileAccess _files;

    /// <summary>Reads the compaction signals of a folder of hook records.</summary>
    /// <param name="directory">The folder of the hook records.</param>
    /// <param name="files">How files are read; on this computer by default.</param>
    public CompactionSignalFiles(string directory, IFileAccess? files = null)
    {
        _directory = directory;
        _files = files ?? LocalFileAccess.Instance;
    }

    /// <inheritdoc />
    public Task<CompactionSignal?> ReadAsync(TabId tabId)
    {
        return Task.Run(() => Read(tabId));
    }

    /// <summary>
    /// Reads a signal as the hook wrote it. A signal whose content cannot be read still tells of a compaction,
    /// started when the file was written.
    /// </summary>
    /// <param name="content">The file's content.</param>
    /// <param name="lastWrite">When the file was written.</param>
    /// <returns>The compaction.</returns>
    public static CompactionSignal SignalOf(byte[] content, DateTimeOffset lastWrite)
    {
        JsonObject? signal = null;
        try
        {
            signal = JsonNode.Parse(content) as JsonObject;
        }
        catch (JsonException)
        {
        }
        DateTimeOffset started = Text(signal, "started_at") is { Length: > 0 } at
            && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)
            ? parsed
            : lastWrite;
        return new CompactionSignal(started, Text(signal, "trigger") == AutomaticTrigger);
    }

    private CompactionSignal? Read(TabId tabId)
    {
        try
        {
            FileSlice? slice = _files.Read(Path.Combine(_directory, tabId + Suffix), 0, MaxSignalBytes);
            return slice is { ReachesEnd: true } ? SignalOf(slice.Data, slice.LastWrite) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Text(JsonObject? node, string key)
    {
        return node?[key]?.GetValueKind() == JsonValueKind.String ? (string)node[key]! : "";
    }
}
