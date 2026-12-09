using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Files;
using ClaudeSessions.Core.Application;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Interfaces;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters;

/// <summary>
/// The state of ClaudeSessions' tabs in one JSON file,
/// <c>{"tabs":[{"tab":…,"mark":…,"attention":…,"context":…,"suggestion":…}]}</c>:
/// ClaudeSessions writes it whenever a state changes, every Conversations reads it, here or through the bridge.
/// </summary>
public sealed class TabStateFile : ITabStatePublisher, ITabStateSource
{
    /// <summary>Largest file accepted; a bigger one is not a state file.</summary>
    public const int MaxBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;
    private readonly IFileAccess _files;
    private readonly object _gate = new();
    private string? _lastWritten;

    /// <summary>Creates the file's reader or writer.</summary>
    /// <param name="path">The file; empty when there is none to read, as from a bridge older than the published states.</param>
    /// <param name="files">Where the file is read; the files of this computer by default.</param>
    public TabStateFile(string path, IFileAccess? files = null)
    {
        _path = path;
        _files = files ?? LocalFileAccess.Instance;
    }

    /// <summary>Writes the states in one step, and only when they changed since the last write.</summary>
    /// <param name="states">The state of each tab; the quiet ones are left out.</param>
    public void Publish(IReadOnlyDictionary<TabId, TabState> states)
    {
        Document document = new([.. states
            .Where(state => state.Value != TabState.Quiet)
            .OrderBy(state => state.Key.ToString(), StringComparer.Ordinal)
            .Select(state => new Entry(state.Key.ToString(), state.Value.Mark.ToString(), state.Value.Attention.ToString(), Context: state.Value.ContextPercent, Suggestion: state.Value.Suggestion))]);
        string json = JsonSerializer.Serialize(document, SerializerOptions);
        lock (_gate)
        {
            if (json == _lastWritten)
            {
                return;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                string temporary = _path + ".tmp";
                File.WriteAllText(temporary, json);
                File.Move(temporary, _path, true);
                _lastWritten = json;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Conversations keeps the previous states until the next change writes them.
            }
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<TabId, TabState>> ReadAsync()
    {
        return Task.Run(Read);
    }

    private IReadOnlyDictionary<TabId, TabState> Read()
    {
        Dictionary<TabId, TabState> states = [];
        if (_path.Length == 0)
        {
            return states;
        }
        byte[]? bytes = _files.ReadSmall(_path, MaxBytes);
        if (bytes is null)
        {
            return states;
        }
        try
        {
            foreach (Entry entry in JsonSerializer.Deserialize<Document>(bytes, SerializerOptions)?.Tabs ?? [])
            {
                if (TabId.TryParse(entry.Tab, out TabId tabId)
                    && Enum.TryParse(entry.Attention, out TabAttention attention) && Enum.IsDefined(attention))
                {
                    // A ClaudeSessions not updated yet writes only whether the session works.
                    TabMark mark = Enum.TryParse(entry.Mark, out TabMark parsed) && Enum.IsDefined(parsed) ? parsed
                        : entry.Working == true ? TabMark.Working
                        : TabMark.None;
                    int? context = entry.Context is >= 0 and <= 100 ? entry.Context : null;
                    string? suggestion = string.IsNullOrWhiteSpace(entry.Suggestion) ? null : PromptSuggestions.Cut(entry.Suggestion);
                    states[tabId] = new TabState(mark, attention, context, suggestion);
                }
            }
        }
        catch (JsonException)
        {
            // Read again at the next poll; a write replaces the file in one step.
        }
        return states;
    }

    private sealed record Document(IReadOnlyList<Entry>? Tabs);

    private sealed record Entry(string? Tab, string? Mark, string? Attention, bool? Working = null, int? Context = null, string? Suggestion = null);
}
