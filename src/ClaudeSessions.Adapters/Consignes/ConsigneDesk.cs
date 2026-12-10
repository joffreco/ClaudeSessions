using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using ClaudeSessions.Core.Consignes.Domain;
using ClaudeSessions.Core.Consignes.Interfaces;

namespace ClaudeSessions.Adapters.Consignes;

/// <summary>
/// The consignes the sessions deposit, read and acted on from Conversations: the folder, and what the user read,
/// ticked, folded and pasted. That state lives in the same file as the Consignes app's, read again before each
/// change, so that the two apps running side by side do not undo each other's changes.
/// </summary>
/// <param name="source">The consignes folder.</param>
/// <param name="store">Where the reading state is kept.</param>
public sealed class ConsigneDesk(IConsigneSource source, IReadingStateStore store)
{
    private ReadingState _state = new();

    /// <summary>Reads every consigne and the reading state, off the interface thread.</summary>
    /// <returns>The consignes.</returns>
    public async Task<IReadOnlyList<Consigne>> ReadAsync()
    {
        (IReadOnlyList<Consigne> consignes, ReadingState state) = await Task.Run(() => (source.ReadAll(), store.Load())).ConfigureAwait(true);
        _state = state;
        return consignes;
    }

    /// <summary>Gets the reading state last read.</summary>
    public ReadingState State => _state;

    /// <summary>Records that the user opened a consigne.</summary>
    /// <param name="consigne">The consigne.</param>
    /// <returns>True when it was unread.</returns>
    public bool Open(Consigne consigne)
    {
        return Change(state => state.MarkSeen(consigne));
    }

    /// <summary>Records that the user folded or unfolded a section of a consigne.</summary>
    /// <param name="key">The consigne.</param>
    /// <param name="heading">The text of the section's heading.</param>
    /// <param name="folded">The new state.</param>
    /// <param name="byDefault">Whether the section is folded by default now.</param>
    public void SetFolded(ConsigneKey key, string heading, bool folded, bool byDefault)
    {
        Change(state =>
        {
            state.SetFolded(key, heading, folded, byDefault);
            return true;
        });
    }

    /// <summary>Ticks or unticks a task; ticking a step the session marked tells the session first.</summary>
    /// <param name="key">The consigne.</param>
    /// <param name="index">The task's position.</param>
    /// <param name="ticked">The new state.</param>
    /// <param name="callbackText">The step's text when the session marked it for a callback; else null.</param>
    /// <returns>Null when done, else why the session could not be told; the task then stays unticked.</returns>
    public string? Tick(ConsigneKey key, int index, bool ticked, string? callbackText)
    {
        if (ticked && callbackText is not null)
        {
            try
            {
                source.SendTick(key, new StepTick(index, callbackText, DateTimeOffset.Now));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return exception.Message;
            }
        }
        Change(state =>
        {
            state.SetTicked(key, index, ticked);
            return true;
        });
        return null;
    }

    /// <summary>Hands the session a result the user pasted, then keeps it in the field.</summary>
    /// <param name="key">The consigne.</param>
    /// <param name="name">The field's name.</param>
    /// <param name="text">What the user pasted.</param>
    /// <returns>Null when sent, else why the session could not get it.</returns>
    public string? SendResult(ConsigneKey key, string name, string text)
    {
        try
        {
            source.SendResult(key, new PastedResult(name, text, DateTimeOffset.Now));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return exception.Message;
        }
        Change(state =>
        {
            state.SetResult(key, name, text);
            return true;
        });
        return null;
    }

    /// <summary>Archives a consigne.</summary>
    /// <param name="key">The consigne.</param>
    /// <returns>Null when archived, else why not.</returns>
    public async Task<string?> ArchiveAsync(ConsigneKey key)
    {
        try
        {
            await Task.Run(() => source.Archive(key)).ConfigureAwait(true);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return exception.Message;
        }
    }

    /// <summary>Opens the folder of a consigne's session in the Explorer, on Windows.</summary>
    /// <param name="folder">The session folder.</param>
    public void OpenFolder(string folder)
    {
        string path = source.PathOf(folder);
        if (OperatingSystem.IsWindows() && Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = false })?.Dispose();
        }
    }

    // Reads the state again, so that a change the Consignes app made since is kept, applies the change and saves.
    private bool Change(Func<ReadingState, bool> change)
    {
        _state = store.Load();
        if (!change(_state))
        {
            return false;
        }
        try
        {
            store.Save(_state);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Kept in memory until the next change saves it.
        }
        return true;
    }
}
