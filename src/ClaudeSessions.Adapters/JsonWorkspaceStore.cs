using System;
using System.IO;
using System.Threading;
using System.Text.Json;
using ClaudeSessions.Adapters.Dto;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Interfaces;

namespace ClaudeSessions.Adapters;

/// <summary>
/// Keeps the workspace in a JSON file. Each save writes a temporary file and moves it over the
/// previous one; an unreadable file is set aside with a .bad suffix and an empty workspace is used. A save that Windows
/// refuses, while another program holds the file a moment (an antivirus, the indexer), is tried again a few times and
/// then given up, the previous file staying: the next save writes the whole workspace again, and a refused save never
/// ends the application and the sessions it runs.
/// </summary>
public sealed class JsonWorkspaceStore : IWorkspaceStore
{
    /// <summary>Suffix of an unreadable workspace file set aside.</summary>
    public const string BadFileSuffix = ".bad";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>How many times a save is tried before it is given up.</summary>
    public const int SaveAttempts = 5;

    /// <summary>The wait between two tries of a save, by default.</summary>
    public static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(40);

    private readonly string _path;
    private readonly TimeSpan _retryDelay;

    /// <summary>Creates the store.</summary>
    /// <param name="path">Path of the workspace file; its folder is created on the first save.</param>
    /// <param name="retryDelay">The wait between two tries of a refused save; <see cref="DefaultRetryDelay"/> when null.</param>
    public JsonWorkspaceStore(string path, TimeSpan? retryDelay = null)
    {
        _path = path;
        _retryDelay = retryDelay ?? DefaultRetryDelay;
    }

    /// <inheritdoc />
    public Workspace Load()
    {
        if (!File.Exists(_path))
        {
            return Workspace.Empty();
        }
        try
        {
            WorkspaceDocument? document = JsonSerializer.Deserialize<WorkspaceDocument>(File.ReadAllText(_path), SerializerOptions);
            return document is null ? SetAside() : WorkspaceDocumentMapper.ToWorkspace(document);
        }
        catch (JsonException)
        {
            return SetAside();
        }
        catch (InvalidDataException)
        {
            return SetAside();
        }
    }

    /// <inheritdoc />
    public void Save(Workspace workspace)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Write(workspace);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == SaveAttempts)
                {
                    return;
                }
                Thread.Sleep(_retryDelay);
            }
        }
    }

    // Writes a temporary file and moves it over the previous one, so that a reader never sees half a file. A workspace
    // the file already holds is not written again: the save every 30 seconds would else touch the file each time, and
    // the devices reading it through the bridge would take that for a change.
    private void Write(Workspace workspace)
    {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (folder is not null)
        {
            Directory.CreateDirectory(folder);
        }
        string json = JsonSerializer.Serialize(WorkspaceDocumentMapper.ToDocument(workspace), SerializerOptions);
        if (File.Exists(_path) && File.ReadAllText(_path) == json)
        {
            return;
        }
        string temporary = _path + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, _path, true);
    }

    private Workspace SetAside()
    {
        File.Move(_path, _path + BadFileSuffix, true);
        return Workspace.Empty();
    }
}
