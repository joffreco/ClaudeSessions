using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using ClaudeSessions.Adapters.Files;

namespace ClaudeSessions.Adapters.Bench;

/// <summary>
/// The bench of second opinions of ollama-local (<c>ollama-ask --record</c>), read from its folder,
/// <c>~/.local/share/ollama-ask</c>: <c>en-cours.json</c> names the question a model is answering,
/// <c>reponses.jsonl</c> holds one answer per line, and <c>notes.jsonl</c> the note a Claude session gave it, matched
/// by date, model and question. Read here or through the bridge, the same way.
/// </summary>
/// <param name="folder">The bench's folder.</param>
/// <param name="files">Where it is read; the files of this computer by default.</param>
public sealed class BenchSource(string folder, IFileAccess? files = null)
{
    /// <summary>Largest file accepted, under the bridge's 4 MB read.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;

    private readonly IFileAccess _files = files ?? LocalFileAccess.Instance;

    /// <summary>Reads the bench as it stands.</summary>
    /// <returns>The question under way and the answers, the newest last; empty when nothing was recorded yet.</returns>
    /// <exception cref="IOException">The folder cannot be read.</exception>
    public BenchState Read()
    {
        Dictionary<(string Date, string Model, string Question), BenchNote> notes = [];
        foreach (JsonElement line in Lines("notes.jsonl"))
        {
            if (Text(line, "date") is string date && Text(line, "model") is string model && Text(line, "question") is string question)
            {
                notes[(date, model, question)] = new BenchNote(
                    Number(line, "score") is double score ? (int)score : 0,
                    Texts(line, "found"),
                    Texts(line, "false_alarms"),
                    Texts(line, "neutral"),
                    line.TryGetProperty("order_ok", out JsonElement order) && order.ValueKind is JsonValueKind.True or JsonValueKind.False ? order.GetBoolean() : null,
                    Text(line, "comment") ?? "");
            }
        }
        List<BenchAnswer> answers = [];
        foreach (JsonElement line in Lines("reponses.jsonl"))
        {
            if (Text(line, "model") is not string model || Text(line, "question") is not string question)
            {
                continue;
            }
            string date = Text(line, "date") ?? "";
            answers.Add(new BenchAnswer(
                model,
                question,
                DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset at) ? at : null,
                Number(line, "seconds"),
                Number(line, "load_s"),
                Number(line, "prompt_tps"),
                Number(line, "answer_tps"),
                Number(line, "answer_tokens") is double tokens ? (int)tokens : null,
                Text(line, "answer"),
                Text(line, "error"),
                notes.GetValueOrDefault((date, model, question))));
        }
        return new BenchState(ReadRunning(), answers);
    }

    private BenchRunning? ReadRunning()
    {
        byte[]? bytes = _files.ReadSmall(Path.Combine(folder, "en-cours.json"), MaxBytes);
        if (bytes is null)
        {
            return null;
        }
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && Text(root, "model") is string model && Text(root, "question") is string question
                && DateTimeOffset.TryParse(Text(root, "started"), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset started)
                ? new BenchRunning(model, question, started)
                : null;
        }
        catch (JsonException)
        {
            return null;  // being replaced: the next read sees it
        }
    }

    // The JSON objects of a JSONL file, a line that does not parse (one being written) left out.
    private List<JsonElement> Lines(string name)
    {
        byte[]? bytes = _files.ReadSmall(Path.Combine(folder, name), MaxBytes);
        List<JsonElement> lines = [];
        if (bytes is null)
        {
            return lines;
        }
        foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    lines.Add(document.RootElement.Clone());
                }
            }
            catch (JsonException)
            {
                // A line cut while being written, or not JSON: skipped.
            }
        }
        return lines;
    }

    private static string? Text(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static double? Number(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
    }

    private static IReadOnlyList<string> Texts(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)]
            : [];
    }
}
