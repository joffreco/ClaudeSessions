using System;
using System.IO;
using System.Text.Json;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters;

/// <summary>
/// Keeps how the user left the Conversations window in a small JSON file,
/// <c>{"Zoom": 1.2, "ListWidth": 320, "LocalModel": true}</c>; a file written before the list width was kept has the
/// zoom alone, and one written before the local model's choice has none, which leaves it off.
/// </summary>
/// <param name="path">The file.</param>
public sealed class ConversationLayoutFile(string path) : IConversationLayoutStore
{
    /// <inheritdoc />
    public ConversationLayout Load()
    {
        try
        {
            PreferencesDocument? document = JsonSerializer.Deserialize<PreferencesDocument>(File.ReadAllText(path));
            return new ConversationLayout(
                document?.Zoom ?? ConversationLayout.Default.Zoom,
                document?.ListWidth ?? ConversationLayout.Default.ListWidth,
                document?.LocalModel ?? false).Normalized();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return ConversationLayout.Default;
        }
    }

    /// <inheritdoc />
    public void Save(ConversationLayout preferences)
    {
        ConversationLayout kept = preferences.Normalized();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new PreferencesDocument(kept.Zoom, kept.ListWidth, kept.LocalModel)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record PreferencesDocument(double? Zoom, double? ListWidth, bool? LocalModel);
}
