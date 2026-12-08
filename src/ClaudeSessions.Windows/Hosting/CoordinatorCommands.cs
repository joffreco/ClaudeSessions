using System.Threading.Tasks;
using System.Windows.Threading;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Windows.Hosting;

/// <summary>
/// Carries out the commands Conversations sends, on the UI thread, through the coordinator. Nothing is typed in a
/// session while Claude Code shows a dialog whose answer the hook waits for, since the keys would answer it.
/// </summary>
/// <param name="dispatcher">The UI thread.</param>
/// <param name="coordinator">Drives the windows.</param>
/// <param name="prompts">The dialogs the hook offers, whose answers are handed to it.</param>
internal sealed class CoordinatorCommands(Dispatcher dispatcher, WindowCoordinator coordinator, PermissionPromptFiles prompts) : ISessionCommands
{
    /// <inheritdoc />
    public Task<PromptOutcome> SendPromptAsync(TabId tabId, string text)
    {
        return prompts.IsWaiting(tabId)
            ? Task.FromResult(PromptOutcome.AwaitingApproval)
            : dispatcher.InvokeAsync(() => coordinator.SubmitPrompt(tabId, text)).Task;
    }

    /// <inheritdoc />
    public Task<WindowOutcome> ShowTabAsync(TabId tabId)
    {
        return dispatcher.InvokeAsync(() => coordinator.ShowTab(tabId)).Task;
    }

    /// <inheritdoc />
    public Task<WindowOutcome> OpenWindowAsync()
    {
        return dispatcher.InvokeAsync(() =>
        {
            coordinator.NewWindow();
            return WindowOutcome.Done;
        }).Task;
    }

    /// <inheritdoc />
    public Task<WindowOutcome> OpenTabAsync(WindowId windowId)
    {
        return dispatcher.InvokeAsync(() => coordinator.NewTabIn(windowId)).Task;
    }

    /// <inheritdoc />
    public Task<WindowOutcome> RenameWindowAsync(WindowId windowId, string? name)
    {
        return dispatcher.InvokeAsync(() => coordinator.RenameWindow(windowId, name)).Task;
    }

    /// <inheritdoc />
    public Task<WindowOutcome> UpdateAsync()
    {
        return dispatcher.InvokeAsync(coordinator.UpdateFromConversations).Task;
    }

    /// <inheritdoc />
    public Task<WindowOutcome> WakeAllAsync()
    {
        return dispatcher.InvokeAsync(() =>
        {
            coordinator.WakeAll();
            return WindowOutcome.Done;
        }).Task;
    }

    /// <inheritdoc />
    public Task<RewindOutcome> RewindAsync(TabId tabId, string prompt, int steps, RewindMode mode)
    {
        return prompts.IsWaiting(tabId)
            ? Task.FromResult(RewindOutcome.AwaitingApproval)
            : dispatcher.InvokeAsync(() => coordinator.RewindAsync(tabId, prompt, steps, mode)).Task.Unwrap();
    }

    /// <inheritdoc />
    public Task<PromptOutcome> SendKeyAsync(TabId tabId, SessionKey key)
    {
        return dispatcher.InvokeAsync(() => coordinator.SendKey(tabId, key)).Task;
    }

    /// <inheritdoc />
    public Task<WindowOutcome> MarkSeenAsync(TabId tabId)
    {
        return dispatcher.InvokeAsync(() => coordinator.MarkSeen(tabId)).Task;
    }

    /// <inheritdoc />
    public Task<WindowOutcome> WakeAsync(TabId tabId)
    {
        return dispatcher.InvokeAsync(() => coordinator.Wake(tabId)).Task;
    }

    /// <inheritdoc />
    public Task<AnswerOutcome> AnswerAsync(TabId tabId, PermissionAnswer answer)
    {
        return dispatcher.InvokeAsync(() =>
            !coordinator.HasTab(tabId) ? AnswerOutcome.NoSuchTab
            : prompts.Answer(tabId, answer) ? AnswerOutcome.Done
            : AnswerOutcome.Expired).Task;
    }

    /// <inheritdoc />
    public Task<AnswerOutcome> ApprovePlanAsync(TabId tabId, bool autoMode)
    {
        return dispatcher.InvokeAsync(() => coordinator.ApprovePlan(tabId, autoMode)).Task;
    }
}
