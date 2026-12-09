using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>Keeps how the user left the Conversations window between two runs.</summary>
public interface IConversationLayoutStore
{
    /// <summary>Reads the kept preferences.</summary>
    /// <returns>The preferences, within their bounds; the defaults when none were kept.</returns>
    ConversationLayout Load();

    /// <summary>Keeps the preferences; a failure is ignored, they are only preferences.</summary>
    /// <param name="preferences">The preferences.</param>
    void Save(ConversationLayout preferences);
}
