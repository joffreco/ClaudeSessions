using System;
using System.Text.Json;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// Reads the <c>agent-&lt;id&gt;.meta.json</c> file Claude Code keeps beside a subagent's transcript: its kind
/// (<c>agentType</c>, or the skill in <c>name</c>), its <c>description</c>, its <c>model</c>, and the flags
/// <c>finished</c> and <c>stoppedByUser</c> it writes when the agent ends.
/// </summary>
internal static class AgentMetaReader
{
    /// <summary>Reads a meta file.</summary>
    /// <param name="bytes">The file's content.</param>
    /// <param name="writtenAt">When the file was last written.</param>
    /// <returns>The meta, or null when the file is not a JSON object.</returns>
    public static AgentMeta? Read(byte[] bytes, DateTimeOffset writtenAt)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            string type = Text(root, "agentType") ?? Text(root, "name") ?? "";
            return new AgentMeta(type, Text(root, "description") ?? "", Text(root, "model"), Flag(root, "finished"), Flag(root, "stoppedByUser"), writtenAt);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static bool Flag(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
    }
}
