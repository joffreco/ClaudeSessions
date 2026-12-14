using ClaudeSessions.Core.Interfaces;

namespace ClaudeSessions.Core.Application;

/// <summary>
/// Whether this computer runs a local model: the menu offers to open its tabs only then. Off until the user turns
/// it on, so that a computer without one shows nothing of it; the choice is kept with the other view preferences.
/// </summary>
public sealed class LocalModelSwitch
{
    private readonly IPreferencesStore _store;

    /// <summary>Creates the switch, on or off as the saved preferences say.</summary>
    /// <param name="store">Where the choice is kept.</param>
    public LocalModelSwitch(IPreferencesStore store)
    {
        _store = store;
        IsEnabled = store.Load().LocalModel;
    }

    /// <summary>True when this computer runs a local model.</summary>
    public bool IsEnabled { get; private set; }

    /// <summary>Turns the local model on or off, and saves the choice.</summary>
    /// <param name="enabled">True when this computer runs a local model.</param>
    /// <returns>True when the choice changed.</returns>
    public bool SetEnabled(bool enabled)
    {
        if (enabled == IsEnabled)
        {
            return false;
        }
        IsEnabled = enabled;
        _store.Save(_store.Load() with { LocalModel = enabled });
        return true;
    }
}
