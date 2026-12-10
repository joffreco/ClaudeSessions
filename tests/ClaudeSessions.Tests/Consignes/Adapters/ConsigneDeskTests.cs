using System.IO;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Consignes;
using ClaudeSessions.Core.Consignes.Domain;
using ClaudeSessions.Tests.Consignes.Fakes;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Consignes.Adapters;

/// <summary>The consignes as Conversations reads and changes them, next to the Consignes app.</summary>
// category N/A §13.4 (malicious): the state file is written by the apps themselves in the user's profile.
public sealed class ConsigneDeskTests
{
    /// <summary>
    /// A change made after the other app saved its own keeps both: the state is read again before each change,
    /// not only at the last read of the folder.
    /// </summary>
    [Fact]
    public async Task Keeps_what_the_other_app_saved_since_the_last_read()
    {
        using TempFolder folder = new();
        string path = Path.Combine(folder.Path, "consignes-state.json");
        Consigne consigne = Make.Consigne("tab", "one");
        ConsigneDesk conversations = new(new FakeConsigneSource([consigne]), new JsonReadingStateStore(path));
        ConsigneDesk consignes = new(new FakeConsigneSource([consigne]), new JsonReadingStateStore(path));
        await conversations.ReadAsync();
        await consignes.ReadAsync();

        Assert.Null(consignes.Tick(consigne.Key, 0, true, null));
        Assert.Null(conversations.Tick(consigne.Key, 1, true, null));

        ReadingState saved = new JsonReadingStateStore(path).Load();
        Assert.True(saved.IsTicked(consigne.Key, 0));
        Assert.True(saved.IsTicked(consigne.Key, 1));
    }

    /// <summary>Opening a consigne marks it read once.</summary>
    [Fact]
    public async Task Opening_marks_read_once()
    {
        using TempFolder folder = new();
        Consigne consigne = Make.Consigne("tab", "one");
        ConsigneDesk desk = new(new FakeConsigneSource([consigne]), new JsonReadingStateStore(Path.Combine(folder.Path, "state.json")));
        await desk.ReadAsync();

        Assert.True(desk.State.IsUnread(consigne));
        Assert.True(desk.Open(consigne));
        Assert.False(desk.Open(consigne));
        Assert.False(desk.State.IsUnread(consigne));
    }
}
