using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// Reads the status lines that <c>wsl/claude-sessions-statusline</c> keeps, two files per session in
/// <c>~/.claude/session-status</c>: <c>&lt;session&gt;.txt</c>, a copy of what the user's own status line
/// command printed for Claude Code, and <c>&lt;session&gt;.json</c>, the input Claude Code gave it, from which
/// the session name is read so that its segment is left out.
/// </summary>
public sealed class StatusLineFiles : IStatusLineSource
{
    /// <summary>Largest file accepted; a bigger one is not a status line.</summary>
    public const long MaxBytes = 64 * 1024;

    private readonly string _directory;
    private readonly IFileAccess _files;

    /// <summary>Creates the source.</summary>
    /// <param name="directory">The ~/.claude/session-status folder, as Windows sees it.</param>
    /// <param name="files">Where the files are read; the files of this computer by default.</param>
    public StatusLineFiles(string directory, IFileAccess? files = null)
    {
        _directory = directory;
        _files = files ?? LocalFileAccess.Instance;
    }

    /// <inheritdoc />
    public Task<StatusLine?> ReadAsync(SessionId session)
    {
        return Task.Run(() => Read(session));
    }

    private StatusLine? Read(SessionId session)
    {
        string? text = ReadFile(session + ".txt");
        return text is null ? null : StatusLineText.Parse(text, SessionNameIn(ReadFile(session + ".json")));
    }

    /// <summary>Reads the share of the context window a session uses, from the input Claude Code last gave its status line.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The percentage, 0 to 100; null when the file or the figure is missing.</returns>
    public int? ContextPercentOf(SessionId session)
    {
        return ContextPercentIn(ReadFile(session + ".json"));
    }

    /// <summary>Reads <c>context_window.used_percentage</c> from a status line's input.</summary>
    /// <param name="input">The JSON Claude Code gave the status line; null for none.</param>
    /// <returns>The percentage, rounded and kept within 0 to 100; null when missing.</returns>
    public static int? ContextPercentIn(string? input)
    {
        if (input is null)
        {
            return null;
        }
        try
        {
            using JsonDocument document = JsonDocument.Parse(input);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("context_window", out JsonElement window)
                && window.ValueKind == JsonValueKind.Object
                && window.TryGetProperty("used_percentage", out JsonElement used)
                && used.ValueKind == JsonValueKind.Number
                ? Math.Clamp((int)Math.Round(used.GetDouble()), 0, 100)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? SessionNameIn(string? input)
    {
        if (input is null)
        {
            return null;
        }
        try
        {
            using JsonDocument document = JsonDocument.Parse(input);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("session_name", out JsonElement name)
                && name.ValueKind == JsonValueKind.String
                ? name.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string? ReadFile(string name)
    {
        try
        {
            byte[]? bytes = _files.ReadSmall(Path.Combine(_directory, name), (int)MaxBytes);
            if (bytes is null)
            {
                return null;
            }
            using StreamReader reader = new(new MemoryStream(bytes), Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
