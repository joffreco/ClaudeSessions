using System.IO;
using ClaudeSessions.Adapters;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Adapters;

/// <summary>Saving and loading the preferences file.</summary>
// category N/A §13.4 (malicious): the preferences file is written by the app itself in the user's profile; unreadable and wrong-typed content is covered.
public sealed class JsonPreferencesStoreTests
{
    /// <summary>Saved preferences load back.</summary>
    [Fact]
    public void Loads_back_the_saved_preferences()
    {
        using TempFolder folder = new();
        JsonPreferencesStore store = new(Path.Combine(folder.Path, "nested", "preferences.json"));
        store.Save(new ViewPreferences(14, 5));

        ViewPreferences loaded = store.Load();

        Assert.Equal(new ViewPreferences(14, 5), loaded);
    }

    /// <summary>A preference left unset loads back unset.</summary>
    [Fact]
    public void Loads_back_a_partial_save()
    {
        using TempFolder folder = new();
        JsonPreferencesStore store = new(folder.File("preferences.json"));
        store.Save(new ViewPreferences(null, 10));

        Assert.Equal(new ViewPreferences(null, 10), store.Load());
    }

    /// <summary>The delay before a tab sleeps loads back with the other preferences.</summary>
    [Fact]
    public void Loads_back_the_delay_before_a_tab_sleeps()
    {
        using TempFolder folder = new();
        JsonPreferencesStore store = new(folder.File("preferences.json"));
        store.Save(new ViewPreferences(null, null, 4));

        ViewPreferences loaded = store.Load();

        Assert.Equal(new ViewPreferences(null, null, 4), loaded);
    }

    /// <summary>The choice to keep outdated tabs awake loads back.</summary>
    [Fact]
    public void Loads_back_outdated_tabs_kept_awake()
    {
        using TempFolder folder = new();
        JsonPreferencesStore store = new(folder.File("preferences.json"));
        store.Save(ViewPreferences.None with { SleepOutdatedTabs = false });

        ViewPreferences loaded = store.Load();

        Assert.False(loaded.SleepOutdatedTabs);
    }

    /// <summary>A file written before the choice existed loads with outdated tabs put to sleep, as before.</summary>
    [Fact]
    public void Loads_outdated_tabs_put_to_sleep_from_a_file_written_before_the_choice_existed()
    {
        using TempFolder folder = new();
        string path = folder.File("preferences.json");
        File.WriteAllText(path, "{\n  \"suspendAfterHours\": 24\n}");
        JsonPreferencesStore store = new(path);

        ViewPreferences loaded = store.Load();

        Assert.Equal(new ViewPreferences(null, null, 24, true), loaded);
    }

    /// <summary>A choice of the wrong type, written by hand, reads as no preference: outdated tabs are put to sleep.</summary>
    [Fact]
    public void Reads_a_choice_of_the_wrong_type_as_no_preference()
    {
        using TempFolder folder = new();
        string path = folder.File("preferences.json");
        File.WriteAllText(path, "{\n  \"sleepOutdatedTabs\": \"no\"\n}");
        JsonPreferencesStore store = new(path);

        ViewPreferences loaded = store.Load();

        Assert.Equal(ViewPreferences.None, loaded);
    }

    /// <summary>The default choice is not written, so that a file with no other preference is still deleted.</summary>
    [Fact]
    public void Writes_nothing_for_outdated_tabs_put_to_sleep()
    {
        using TempFolder folder = new();
        string path = folder.File("preferences.json");
        JsonPreferencesStore store = new(path);

        store.Save(new ViewPreferences(14, null));

        Assert.DoesNotContain("sleepOutdatedTabs", File.ReadAllText(path), System.StringComparison.Ordinal);
    }

    /// <summary>The local model turned on loads back; left off, it is not written, and a file without it reads as off.</summary>
    [Fact]
    public void Loads_back_the_local_model_and_writes_nothing_while_it_is_off()
    {
        using TempFolder folder = new();
        string path = folder.File("preferences.json");
        JsonPreferencesStore store = new(path);

        store.Save(new ViewPreferences(14, null));
        Assert.DoesNotContain("localModel", File.ReadAllText(path), System.StringComparison.Ordinal);
        Assert.False(store.Load().LocalModel);

        store.Save(new ViewPreferences(14, null, LocalModel: true));
        Assert.Equal(new ViewPreferences(14, null, LocalModel: true), store.Load());
    }

    /// <summary>A file saved before the delay existed loads with no delay.</summary>
    [Fact]
    public void Loads_no_delay_from_a_file_written_before_it_existed()
    {
        using TempFolder folder = new();
        string path = folder.File("preferences.json");
        File.WriteAllText(path, "{\n  \"fontSize\": 14,\n  \"wheelLines\": 5\n}");
        JsonPreferencesStore store = new(path);

        ViewPreferences loaded = store.Load();

        Assert.Equal(new ViewPreferences(14, 5, null), loaded);
    }

    /// <summary>No file means no preference.</summary>
    [Fact]
    public void Loads_nothing_when_no_file_exists()
    {
        using TempFolder folder = new();
        JsonPreferencesStore store = new(folder.File("preferences.json"));

        Assert.Equal(ViewPreferences.None, store.Load());
    }

    /// <summary>Saving no preference at all deletes the file.</summary>
    [Fact]
    public void Saving_no_preference_deletes_the_file()
    {
        using TempFolder folder = new();
        string path = folder.File("preferences.json");
        JsonPreferencesStore store = new(path);
        store.Save(new ViewPreferences(14, null));

        store.Save(ViewPreferences.None);

        Assert.False(File.Exists(path));
    }

    /// <summary>Saving no preference without a file does not fail.</summary>
    [Fact]
    public void Saving_no_preference_without_a_file_does_nothing()
    {
        using TempFolder folder = new();
        JsonPreferencesStore store = new(folder.File("preferences.json"));

        store.Save(ViewPreferences.None);

        Assert.Equal(ViewPreferences.None, store.Load());
    }

    /// <summary>A file that is not JSON counts as no preference.</summary>
    [Fact]
    public void Reads_an_unreadable_file_as_no_preference()
    {
        using TempFolder folder = new();
        string path = folder.File("preferences.json");
        File.WriteAllText(path, "{ not json");
        JsonPreferencesStore store = new(path);

        Assert.Equal(ViewPreferences.None, store.Load());
    }
}
