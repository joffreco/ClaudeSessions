using System.Collections.Generic;
using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>
/// What Conversations asks of ClaudeSessions, which runs the sessions: Conversations sends these
/// commands, ClaudeSessions carries them out.
/// </summary>
public interface ISessionCommands
{
    /// <summary>Types a message into a tab's session and submits it, as if the user typed it.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="text">The message; it may span several lines.</param>
    /// <returns>What became of it.</returns>
    Task<PromptOutcome> SendPromptAsync(TabId tabId, string text);

    /// <summary>Shows a tab in front in ClaudeSessions, to answer a menu or a question of Claude Code in its terminal.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>Done, or NoSuchWindow when no open window holds the tab.</returns>
    Task<WindowOutcome> ShowTabAsync(TabId tabId);

    /// <summary>Opens a new window with one tab in the default directory, or one that chats with the local model.</summary>
    /// <param name="kind">What the tab runs.</param>
    /// <returns>What became of the command.</returns>
    Task<WindowOutcome> OpenWindowAsync(TabKind kind = TabKind.Claude);

    /// <summary>Opens a new tab in a window, in the directory of its selected tab, or one that chats with the local model.</summary>
    /// <param name="windowId">The window.</param>
    /// <param name="kind">What the tab runs.</param>
    /// <returns>What became of the command.</returns>
    Task<WindowOutcome> OpenTabAsync(WindowId windowId, TabKind kind = TabKind.Claude);

    /// <summary>Names an open window, shown instead of its number, or takes its name away.</summary>
    /// <param name="windowId">The window.</param>
    /// <param name="name">The name as typed; null or nothing but spaces takes the name away.</param>
    /// <returns>Done, or NoSuchWindow when no open window has this id.</returns>
    Task<WindowOutcome> RenameWindowAsync(WindowId windowId, string? name);

    /// <summary>
    /// Starts the update of the apps from ClaudeSessions, which asks its questions in its own window, then quits
    /// with the other apps and comes back with them; it returns as soon as the update has started.
    /// </summary>
    /// <returns>Done once started, or NoSuchWindow when ClaudeSessions has no open window to ask from.</returns>
    Task<WindowOutcome> UpdateAsync();

    /// <summary>
    /// Starts waking, in every open window of ClaudeSessions, the sessions of the tabs asleep or not shown yet;
    /// it returns at once, the sessions start one after the other.
    /// </summary>
    /// <returns>What became of the command.</returns>
    Task<WindowOutcome> WakeAllAsync();

    /// <summary>
    /// Starts the session of a tab asleep or not shown yet, without selecting it, as Conversations shows its
    /// conversation; a tab whose session runs is left as it is.
    /// </summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>Done, or NoSuchWindow when no open window holds the tab.</returns>
    Task<WindowOutcome> WakeAsync(TabId tabId);

    /// <summary>
    /// Takes a tab's session back to before one of the user's messages through the <c>/rewind</c> menu of Claude Code,
    /// without bringing the tab to the front. Claude Code puts the message back in its field, which the rewind empties.
    /// </summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="prompt">The text of the message to go back to, to check that the menu points at it.</param>
    /// <param name="steps">How far up the menu's list the message sits: 1 for the last message, 2 for the one before.</param>
    /// <param name="mode">What to restore.</param>
    /// <returns>What became of the rewind.</returns>
    Task<RewindOutcome> RewindAsync(TabId tabId, string prompt, int steps, RewindMode mode);

    /// <summary>Presses a key in a tab's terminal, as if the user pressed it there, without bringing the tab to the front.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="key">The key.</param>
    /// <returns>Sent, or why it was not; a key goes through even while the session asks for an approval.</returns>
    Task<PromptOutcome> SendKeyAsync(TabId tabId, SessionKey key);

    /// <summary>
    /// Tells ClaudeSessions that the user looks at a tab in Conversations: its color goes everywhere, but an
    /// approval it asks for keeps blocking the messages until the user looks at it in ClaudeSessions.
    /// </summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>Done, or NoSuchWindow when no open window holds the tab.</returns>
    Task<WindowOutcome> MarkSeenAsync(TabId tabId);

    /// <summary>
    /// Answers a dialog of Claude Code the hook offered to Conversations (a question, a permission, a plan to
    /// change): ClaudeSessions hands the answer to the hook, which gives it to Claude Code.
    /// </summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="answer">The answer.</param>
    /// <returns>Done, or Expired when the dialog no longer waits.</returns>
    Task<AnswerOutcome> AnswerAsync(TabId tabId, PermissionAnswer answer);

    /// <summary>
    /// Approves the plan a tab's session shows, by choosing « Yes » in its dialog with the keys, as the hook cannot
    /// approve a plan: Claude Code leaves that to the user.
    /// </summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="autoMode">True for « Yes, and use auto mode », false for « Yes, manually approve edits ».</param>
    /// <returns>Done, or Expired when no plan dialog shows.</returns>
    Task<AnswerOutcome> ApprovePlanAsync(TabId tabId, bool autoMode);

    /// <summary>Reads what a tab's terminal shows, for Conversations to draw a menu of Claude Code.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>The screen, or null when no running session has this tab or ClaudeSessions cannot be reached.</returns>
    Task<TerminalView?> ReadScreenAsync(TabId tabId);

    /// <summary>Types characters in a tab's terminal, without Enter, as in a menu's filter or to pick a numbered choice.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="text">The characters, on one line.</param>
    /// <returns>Sent, or why they were not.</returns>
    Task<PromptOutcome> TypeAsync(TabId tabId, string text);

    /// <summary>
    /// Starts checking for an update of the apps, without asking anything on the computer: the yes is asked in
    /// Conversations, which follows the check with <see cref="ReadUpdateStatusAsync"/>.
    /// </summary>
    /// <returns>Where the update stands, or null when ClaudeSessions cannot be reached or does not know this command.</returns>
    Task<UpdateStatus?> CheckUpdateAsync();

    /// <summary>Tells where the update asked from Conversations stands.</summary>
    /// <returns>Where it stands, or null when ClaudeSessions cannot be reached.</returns>
    Task<UpdateStatus?> ReadUpdateStatusAsync();

    /// <summary>
    /// Installs the version a check found, once the user said yes in Conversations: compiles it, then quits for the
    /// installer, or, for Conversations alone, lets the installer replace it while ClaudeSessions keeps running.
    /// </summary>
    /// <param name="head">The commit the user agreed to, which must still be the one found.</param>
    /// <param name="target">What the update replaces.</param>
    /// <returns>Where the update stands, or null when ClaudeSessions cannot be reached or, for Conversations alone, is too old to do it.</returns>
    Task<UpdateStatus?> ApplyUpdateAsync(string head, UpdateTarget target);

    /// <summary>Lists the models of the local model's server, for the ✦ menu of a tab that chats with it.</summary>
    /// <returns>The models; null when ClaudeSessions or the server cannot be reached, or ClaudeSessions does not know this command.</returns>
    Task<IReadOnlyList<ModelChoice>?> ListLocalModelsAsync();
}
