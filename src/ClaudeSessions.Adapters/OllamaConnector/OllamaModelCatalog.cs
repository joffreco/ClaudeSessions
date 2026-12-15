using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.OllamaConnector;

/// <summary>
/// Lists the models of the Ollama server that can call tools, as ollama-connector's /modele does, since its chat needs
/// them: <c>/api/tags</c> names them with their capabilities (asked one by one with <c>/api/show</c> of a server too old
/// to give them there). The model chosen is the one ollama-connector keeps in <c>~/.config/local-model/model</c>.
/// </summary>
public sealed class OllamaModelCatalog : ILocalModelCatalog
{
    private const string Tools = "tools";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private readonly Uri _server;
    private readonly string _choiceFile;

    /// <summary>Creates the catalog.</summary>
    /// <param name="server">The server's address, such as <c>http://127.0.0.1:11434</c>.</param>
    /// <param name="choiceFile">The file holding the model ollama-connector chose, as Windows sees it.</param>
    public OllamaModelCatalog(string server, string choiceFile)
    {
        _server = new Uri(server.TrimEnd('/') + "/");
        _choiceFile = choiceFile;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ModelChoice>?> ListAsync()
    {
        try
        {
            string tags = await Http.GetStringAsync(new Uri(_server, "api/tags")).ConfigureAwait(false);
            List<ModelEntry> entries = Entries(tags);
            for (int index = 0; index < entries.Count; index++)
            {
                if (entries[index].Capabilities is null)
                {
                    entries[index] = entries[index] with { Capabilities = await CapabilitiesAsync(entries[index].Name).ConfigureAwait(false) };
                }
            }
            return Choices(entries, Chosen());
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads the models <c>/api/tags</c> names.</summary>
    /// <param name="tags">Its answer.</param>
    /// <returns>Each model's name, size in bytes and capabilities, null when the answer does not give them.</returns>
    public static List<ModelEntry> Entries(string tags)
    {
        using JsonDocument document = JsonDocument.Parse(tags);
        List<ModelEntry> entries = [];
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("models", out JsonElement models)
            || models.ValueKind != JsonValueKind.Array)
        {
            return entries;
        }
        foreach (JsonElement model in models.EnumerateArray())
        {
            if (model.ValueKind != JsonValueKind.Object || !model.TryGetProperty("name", out JsonElement name) || name.GetString() is not string text)
            {
                continue;
            }
            long size = model.TryGetProperty("size", out JsonElement bytes) && bytes.TryGetInt64(out long value) ? value : 0;
            entries.Add(new ModelEntry(text, size, CapabilitiesIn(model)));
        }
        return entries;
    }

    /// <summary>Keeps the models that can call tools, sorted by name, the chosen one marked current.</summary>
    /// <param name="entries">The server's models.</param>
    /// <param name="chosen">The model ollama-connector chose; null when unknown.</param>
    /// <returns>The choices, each with its size in gigabytes, written the French way.</returns>
    public static IReadOnlyList<ModelChoice> Choices(IEnumerable<ModelEntry> entries, string? chosen)
    {
        return
        [
            .. entries
                .Where(entry => entry.Capabilities?.Contains(Tools) == true)
                .OrderBy(entry => entry.Name, StringComparer.Ordinal)
                .Select(entry => new ModelChoice(entry.Name, entry.Name, Gigabytes(entry.Size), entry.Name == chosen)),
        ];
    }

    private static string Gigabytes(long size)
    {
        return size <= 0 ? "" : (size / 1e9).ToString("0.0", CultureInfo.GetCultureInfo("fr-CA")) + " Go";
    }

    private static string[]? CapabilitiesIn(JsonElement element)
    {
        return element.TryGetProperty("capabilities", out JsonElement capabilities) && capabilities.ValueKind == JsonValueKind.Array
            ? [.. capabilities.EnumerateArray().Select(capability => capability.GetString() ?? "")]
            : null;
    }

    private async Task<string[]> CapabilitiesAsync(string model)
    {
        using StringContent body = new(JsonSerializer.Serialize(new { model }), Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await Http.PostAsync(new Uri(_server, "api/show"), body).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        return CapabilitiesIn(document.RootElement) ?? [];
    }

    private string? Chosen()
    {
        try
        {
            return File.Exists(_choiceFile) ? File.ReadAllText(_choiceFile).Trim() : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>A model of the Ollama server, as <c>/api/tags</c> names it.</summary>
/// <param name="Name">Its name, such as <c>qwen3-coder:30b</c>.</param>
/// <param name="Size">Its size in bytes; 0 when unknown.</param>
/// <param name="Capabilities">What it can do, such as <c>tools</c>; null when the server did not say.</param>
public sealed record ModelEntry(string Name, long Size, IReadOnlyCollection<string>? Capabilities);
