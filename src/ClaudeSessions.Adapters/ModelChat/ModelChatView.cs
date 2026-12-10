using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClaudeSessions.Adapters.ModelChat;

/// <summary>One message of the model chat.</summary>
/// <param name="Role"><c>user</c> for the owner, <c>assistant</c> for the model.</param>
/// <param name="Text">What was said.</param>
/// <param name="At">When it was recorded.</param>
public sealed record ModelChatMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("at")] DateTimeOffset? At)
{
    /// <summary>Gets a value indicating whether the owner wrote it.</summary>
    [JsonIgnore]
    public bool FromOwner => Role == "user";
}

/// <summary>The model chat as the joff-quizz API shows it: its messages, and whether the model is answering.</summary>
/// <param name="Messages">The messages, oldest first.</param>
/// <param name="Busy">Whether the model is writing its answer.</param>
public sealed record ModelChatView(
    [property: JsonPropertyName("messages")] IReadOnlyList<ModelChatMessage> Messages,
    [property: JsonPropertyName("busy")] bool Busy)
{
    /// <summary>Reads the API's JSON.</summary>
    /// <param name="json">The body of <see cref="IModelChat.ReadAsync"/>.</param>
    /// <returns>The chat; empty when the body holds no messages.</returns>
    /// <exception cref="JsonException">The body is not the chat's JSON.</exception>
    public static ModelChatView Parse(string json)
    {
        ModelChatView? view = JsonSerializer.Deserialize<ModelChatView>(json);
        return view is null ? new ModelChatView([], false) : view with { Messages = view.Messages ?? [] };
    }
}
