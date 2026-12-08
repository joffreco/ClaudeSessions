using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>The dialogs of Claude Code waiting for the user, as the hook offers them to Conversations.</summary>
public interface IPermissionPrompts
{
    /// <summary>Reads the dialog a tab's session waits on.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>The dialog, or null when none is offered.</returns>
    Task<PermissionPrompt?> ReadAsync(TabId tabId);
}
