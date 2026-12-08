using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>Reading the /rewind menu of Claude Code in what its terminal writes.</summary>
public sealed class RewindMenuTextTests
{
    // The screen of choices of a message after which a file changed, drawn in pieces as Claude Code 2.1 does.
    private const string ChoicesWithCode =
        "\u001b[2K\u001b[1G  Restore to the point before you sent this message:\r\n  │ Use the Write tool\u001b[1C to create a.txt\r\n"
        + "\u001b[38;2;177;185;249m❯ 1. Restore code and conversation\u001b[39m\r\n  2.\u001b[1CRestore\u001b[1Cconversation\r\n"
        + "  3. Restore code\r\n  4. Summarize from here\r\n  5. Summarize up to here\r\n  6. Never mind\r\n\u001b]0;✳ Claude Code\u0007";

    // The same screen for a message after which no file changed.
    private const string ChoicesWithoutCode =
        "  │ List every request\r\n❯ 1. Restore conversation\r\n  2. Summarize from here\r\n  3. Summarize up to here\r\n  4. Never mind\r\n";

    /// <summary>Escape sequences, spaces and box rules go; the visible characters stay in order.</summary>
    [Fact]
    public void Keeps_only_visible_characters()
    {
        Assert.Equal("Restorethecodeand/orconversation", RewindMenuText.Visible("\u001b[1mRestore the\u001b[22m code\r\n and/or │ conversation\u001b]0;title\u0007"));
    }

    /// <summary>Each restore is found under its own number, which shifts when no file changed.</summary>
    [Theory]
    [InlineData(ChoicesWithCode, RewindMode.CodeAndConversation, '1')]
    [InlineData(ChoicesWithCode, RewindMode.Conversation, '2')]
    [InlineData(ChoicesWithCode, RewindMode.Code, '3')]
    [InlineData(ChoicesWithoutCode, RewindMode.Conversation, '1')]
    public void Finds_the_key_of_a_restore(string output, RewindMode mode, char key)
    {
        Assert.Equal(key, RewindMenuText.ChoiceKey(RewindMenuText.Visible(output), mode));
    }

    /// <summary>A code restore that the menu does not offer has no key.</summary>
    [Theory]
    [InlineData(RewindMode.Code)]
    [InlineData(RewindMode.CodeAndConversation)]
    public void Finds_no_code_restore_when_no_file_changed(RewindMode mode)
    {
        Assert.Null(RewindMenuText.ChoiceKey(RewindMenuText.Visible(ChoicesWithoutCode), mode));
    }

    // The plan dialog of Claude Code 2.1.
    private const string PlanDialog =
        "  Claude has written up a plan and is ready to execute. Would you like to proceed?\r\n"
        + "\u001b[1m❯ 1. Yes, and use auto mode\u001b[22m\r\n    2. Yes, manually approve edits\r\n    3. Tell Claude what to change\r\n";

    /// <summary>Each way of approving a plan is found under its number; the first « Yes » stands in when one is missing.</summary>
    [Fact]
    public void Finds_the_key_that_approves_a_plan()
    {
        string visible = RewindMenuText.Visible(PlanDialog);

        Assert.Contains(RewindMenuText.PlanShown, visible, System.StringComparison.Ordinal);
        Assert.Equal('1', RewindMenuText.PlanApprovalKey(visible, autoMode: true));
        Assert.Equal('2', RewindMenuText.PlanApprovalKey(visible, autoMode: false));
        Assert.Equal('1', RewindMenuText.PlanApprovalKey(RewindMenuText.Visible("❯ 1. Yes, and auto-accept edits\r\n  2. No"), autoMode: false));
        Assert.Null(RewindMenuText.PlanApprovalKey(RewindMenuText.Visible("❯ 1. Tell Claude what to change"), autoMode: true));
    }

    /// <summary>The start of the first line of a message is what the menu is checked against.</summary>
    [Fact]
    public void Checks_the_message_by_the_start_of_its_first_line()
    {
        string key = RewindMenuText.MessageKey("Use the Write tool to create a.txt containing exactly: v1.\nSecond line");

        Assert.Equal("UsetheWritetooltocreatea", key);
        Assert.Contains(key, RewindMenuText.Visible(ChoicesWithCode), System.StringComparison.Ordinal);
    }

    /// <summary>The journal reads the terminal as words, without escapes, keeping the end when it is long.</summary>
    [Fact]
    public void Reads_the_terminal_as_words_for_the_journal()
    {
        string output = "\u001b[2K\u001b[1G> parle moi\r\n\u001b[38;5;246m  ? for shortcuts\u001b[39m   \r\n";

        Assert.Equal("> parle moi ? for shortcuts", RewindMenuText.Readable(output, 100));
        Assert.Equal("shortcuts", RewindMenuText.Readable(output, 9));
    }

    /// <summary>The journal keeps a message's length and start on one line.</summary>
    [Fact]
    public void Shortens_a_message_for_the_journal()
    {
        Assert.Equal("7 chars \"un deux\"", ClaudeSessions.Adapters.SubmitTrace.Excerpt("un\ndeux"));
        Assert.StartsWith("100 chars \"" + new string('a', 60) + "…\"", ClaudeSessions.Adapters.SubmitTrace.Excerpt(new string('a', 100)), System.StringComparison.Ordinal);
    }
}
