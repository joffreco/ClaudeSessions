using System.Collections.Generic;
using System.Threading.Tasks;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>Sends the commands of <see cref="SessionCommandProtocol"/> through a channel that carries one request line and returns one answer line.</summary>
public abstract class SessionCommandClient : ISessionCommands
{
    /// <inheritdoc />
    public async Task<PromptOutcome> SendPromptAsync(TabId tabId, string text)
    {
        return SessionCommandProtocol.Parse(await SendAsync(SessionCommandProtocol.Prompt(tabId, text)).ConfigureAwait(false), PromptOutcome.Unreachable);
    }

    /// <inheritdoc />
    public Task<WindowOutcome> ShowTabAsync(TabId tabId) => SendWindowAsync(SessionCommandProtocol.Show(tabId));

    /// <inheritdoc />
    public Task<WindowOutcome> OpenWindowAsync(TabKind kind = TabKind.Claude) => SendWindowAsync(SessionCommandProtocol.Window(kind));

    /// <inheritdoc />
    public Task<WindowOutcome> OpenTabAsync(WindowId windowId, TabKind kind = TabKind.Claude) => SendWindowAsync(SessionCommandProtocol.Tab(windowId, kind));

    /// <inheritdoc />
    public Task<WindowOutcome> RenameWindowAsync(WindowId windowId, string? name) => SendWindowAsync(SessionCommandProtocol.Rename(windowId, name));

    /// <inheritdoc />
    public Task<WindowOutcome> UpdateAsync() => SendWindowAsync(SessionCommandProtocol.Update());

    /// <inheritdoc />
    public Task<WindowOutcome> WakeAllAsync() => SendWindowAsync(SessionCommandProtocol.Wake());

    /// <inheritdoc />
    public Task<WindowOutcome> MarkSeenAsync(TabId tabId) => SendWindowAsync(SessionCommandProtocol.Seen(tabId));

    /// <inheritdoc />
    public Task<WindowOutcome> WakeAsync(TabId tabId) => SendWindowAsync(SessionCommandProtocol.WakeTab(tabId));

    /// <inheritdoc/>
    public async Task<AnswerOutcome> AnswerAsync(TabId tabId, PermissionAnswer answer)
    {
        return SessionCommandProtocol.Parse(await SendAsync(SessionCommandProtocol.Answer(tabId, answer)).ConfigureAwait(false), AnswerOutcome.Unreachable);
    }

    /// <inheritdoc/>
    public async Task<AnswerOutcome> ApprovePlanAsync(TabId tabId, bool autoMode)
    {
        return SessionCommandProtocol.Parse(await SendAsync(SessionCommandProtocol.ApprovePlan(tabId, autoMode)).ConfigureAwait(false), AnswerOutcome.Unreachable);
    }

    /// <inheritdoc/>
    public async Task<PromptOutcome> SendKeyAsync(TabId tabId, SessionKey key)
    {
        return SessionCommandProtocol.Parse(await SendAsync(SessionCommandProtocol.Key(tabId, key)).ConfigureAwait(false), PromptOutcome.Unreachable);
    }

    /// <inheritdoc/>
    public async Task<RewindOutcome> RewindAsync(TabId tabId, string prompt, int steps, RewindMode mode)
    {
        return SessionCommandProtocol.Parse(await SendAsync(SessionCommandProtocol.Rewind(tabId, prompt, steps, mode)).ConfigureAwait(false), RewindOutcome.Unreachable);
    }

    /// <inheritdoc/>
    public async Task<TerminalView?> ReadScreenAsync(TabId tabId)
    {
        return SessionCommandProtocol.ScreenOf(await SendAsync(SessionCommandProtocol.Screen(tabId)).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public async Task<PromptOutcome> TypeAsync(TabId tabId, string text)
    {
        return SessionCommandProtocol.Parse(await SendAsync(SessionCommandProtocol.Type(tabId, text)).ConfigureAwait(false), PromptOutcome.Unreachable);
    }

    /// <inheritdoc/>
    public async Task<UpdateStatus?> CheckUpdateAsync()
    {
        return SessionCommandProtocol.UpdateOf(await SendAsync(SessionCommandProtocol.CheckUpdateLine()).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public async Task<UpdateStatus?> ReadUpdateStatusAsync()
    {
        return SessionCommandProtocol.UpdateOf(await SendAsync(SessionCommandProtocol.UpdateStatusLine()).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public async Task<UpdateStatus?> ApplyUpdateAsync(string head, UpdateTarget target)
    {
        return SessionCommandProtocol.UpdateOf(await SendAsync(SessionCommandProtocol.ApplyUpdateLine(head, target)).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ModelChoice>?> ListLocalModelsAsync()
    {
        return SessionCommandProtocol.ModelsOf(await SendAsync(SessionCommandProtocol.Models()).ConfigureAwait(false));
    }

    /// <summary>Sends one request line and returns the answer line.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The answer, or null when ClaudeSessions cannot be reached.</returns>
    protected abstract Task<string?> SendAsync(string request);

    private async Task<WindowOutcome> SendWindowAsync(string request)
    {
        return SessionCommandProtocol.Parse(await SendAsync(request).ConfigureAwait(false), WindowOutcome.Unreachable);
    }
}
