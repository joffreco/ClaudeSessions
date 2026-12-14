using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.ClaudeCode.Dto;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Interfaces;

namespace ClaudeSessions.Adapters.ClaudeCode;

/// <summary>
/// Reads the records claude-sessions-hook.sh writes in the folder the app gives it, one file per tab.
/// </summary>
public sealed class HookFileTabSessionSource : ITabSessionSource
{
    /// <summary>Largest record accepted; a bigger file is not a hook record.</summary>
    public const long MaxRecordBytes = 16 * 1024;

    private readonly string _directory;
    private readonly IFileAccess _files;

    /// <summary>Creates the source.</summary>
    /// <param name="directory">Folder of the records, as Windows sees it.</param>
    /// <param name="files">Where the records are read; the files of this computer by default.</param>
    public HookFileTabSessionSource(string directory, IFileAccess? files = null)
    {
        _directory = directory;
        _files = files ?? LocalFileAccess.Instance;
    }

    /// <inheritdoc />
    public Task<SessionId?> ReadAsync(TabId tabId)
    {
        return Task.Run(() => Read(tabId));
    }

    /// <inheritdoc />
    public void Forget(TabId tabId)
    {
        try
        {
            _files.Delete(RecordPath(tabId));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private SessionId? Read(TabId tabId)
    {
        try
        {
            if (_files.ReadSmall(RecordPath(tabId), (int)MaxRecordBytes) is not byte[] bytes)
            {
                return null;
            }
            HookRecordDocument? record = JsonSerializer.Deserialize<HookRecordDocument>(bytes);
            return Validate(record, tabId);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static SessionId? Validate(HookRecordDocument? record, TabId tabId)
    {
        if (record is null || !TabId.TryParse(record.TabId, out TabId recordedTab) || recordedTab != tabId)
        {
            return null;
        }
        return SessionId.TryParse(record.SessionId, out SessionId sessionId) ? sessionId : null;
    }

    private string RecordPath(TabId tabId)
    {
        return Path.Combine(_directory, tabId + ".json");
    }
}
