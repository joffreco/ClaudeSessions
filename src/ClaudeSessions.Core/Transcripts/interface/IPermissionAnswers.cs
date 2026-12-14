using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>The dialogs a tab's session waits on, as the app that runs the tabs sees them: it answers them for Conversations.</summary>
public interface IPermissionAnswers
{
    /// <summary>Tells whether a tab's session shows a dialog whose answer is awaited.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True while the answer is awaited; a message typed meanwhile would land in the dialog.</returns>
    bool IsWaiting(TabId tabId);

    /// <summary>Hands the user's answer to the dialog that waits for it.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="answer">The answer.</param>
    /// <returns>True when the dialog still waited and got the answer.</returns>
    bool Answer(TabId tabId, PermissionAnswer answer);
}
