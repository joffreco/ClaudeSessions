using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.ClaudeCode;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>The reader of each kind of tab's screen.</summary>
public sealed class SessionScreenReaderTests
{
    // Claude Code's field, holding a message, between its two rules as wide as the screen.
    private static readonly string Field = new string('─', 40) + "\r\n❯ parle moi\r\n" + new string('─', 40) + "\r\n";

    private const string PlanDialog =
        "  Would you like to proceed?\r\n\u001b[1m❯ 1. Yes, and use auto mode\u001b[22m\r\n    2. Yes, manually approve edits\r\n";

    private const string Choices =
        "  │ Use the Write tool to create a.txt\r\n❯ 1. Restore code and conversation\r\n  2. Restore conversation\r\n  3. Never mind\r\n";

    /// <summary>A Claude tab gets Claude Code's reader, any other tab one that reads nothing.</summary>
    [Fact]
    public void Picks_the_reader_after_the_kind()
    {
        Assert.Same(ClaudeCodeScreenReader.Instance, SessionScreenReaders.Of(TabKind.Claude));
        Assert.Same(PlainScreenReader.Instance, SessionScreenReaders.Of(TabKind.Ministral));
    }

    /// <summary>Claude Code's reader finds its field, its plan dialog and its rewind menu.</summary>
    [Fact]
    public void Reads_the_screen_of_Claude_Code()
    {
        ISessionScreenReader reader = SessionScreenReaders.Of(TabKind.Claude);
        TerminalScreen screen = new(40, 6);
        screen.Feed(Field);

        Assert.Equal("parle moi", reader.PromptField(screen));
        Assert.Equal('2', reader.PlanApprovalKey(PlanDialog, autoMode: false));
        Assert.Null(reader.PlanApprovalKey("❯ 1. Yes", autoMode: true));
        IRewindMenuReader menu = Assert.IsAssignableFrom<IRewindMenuReader>(reader.RewindMenu);
        Assert.True(menu.ChoicesShown(Choices));
        Assert.True(menu.PointsAt(Choices, "Use the Write tool to create a.txt"));
        Assert.False(menu.PointsAt(Choices, "Something else entirely"));
        Assert.Equal('2', menu.ChoiceKey(Choices, RewindMode.Conversation));
    }

    /// <summary>The plain reader finds no field, no dialog and no menu, whatever the screen shows.</summary>
    [Fact]
    public void Reads_nothing_on_a_screen_it_does_not_know()
    {
        ISessionScreenReader reader = SessionScreenReaders.Of(TabKind.Ministral);
        TerminalScreen screen = new(40, 6);
        screen.Feed(Field);

        Assert.Null(reader.PromptField(screen));
        Assert.Null(reader.PromptSuggestion(screen));
        Assert.Null(reader.PlanApprovalKey(PlanDialog, autoMode: true));
        Assert.Null(reader.RewindMenu);
    }
}
