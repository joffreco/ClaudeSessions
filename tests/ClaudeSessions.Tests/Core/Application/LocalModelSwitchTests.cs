using ClaudeSessions.Core.Application;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Core.Application;

/// <summary>Saying whether this computer runs a local model, whose tabs the menu then offers.</summary>
// category N/A §13.4 (malicious): the choice comes from the app's own menu and its own preferences file; no trust boundary is crossed.
public sealed class LocalModelSwitchTests
{
    /// <summary>Without a saved choice the local model is off, so that a computer without one shows nothing of it.</summary>
    [Fact]
    public void Is_off_until_turned_on()
    {
        LocalModelSwitch localModel = new(new InMemoryPreferencesStore(ViewPreferences.None));

        Assert.False(localModel.IsEnabled);
    }

    /// <summary>Turning it on saves the choice beside the other preferences, which stay as they were.</summary>
    [Fact]
    public void Saves_the_choice_and_keeps_the_other_preferences()
    {
        InMemoryPreferencesStore store = new(new ViewPreferences(14, 5));
        LocalModelSwitch localModel = new(store);

        Assert.True(localModel.SetEnabled(true));
        Assert.False(localModel.SetEnabled(true));

        Assert.True(localModel.IsEnabled);
        Assert.Equal(new ViewPreferences(14, 5, LocalModel: true), store.Load());
        Assert.True(new LocalModelSwitch(store).IsEnabled);
    }
}
