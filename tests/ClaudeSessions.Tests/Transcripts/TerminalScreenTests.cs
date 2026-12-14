using ClaudeSessions.Adapters.ClaudeCode;
using ClaudeSessions.Adapters.Transcripts;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>The screen rebuilt from a session's output, and the field of Claude Code read on it.</summary>
public sealed class TerminalScreenTests
{
    private const string Esc = "\u001b";
    private static readonly string Rule = new('─', 40);

    /// <summary>Text lands where the cursor is put, and erasing a line clears it from the cursor on.</summary>
    [Fact]
    public void Writes_at_the_cursor_and_erases()
    {
        TerminalScreen screen = new(20, 4);

        screen.Feed($"{Esc}[2;3Hhello{Esc}[1;1Hfirst line{Esc}[1;6H{Esc}[K");

        Assert.Equal("first", screen.Line(0));
        Assert.Equal("  hello", screen.Line(1));
    }

    /// <summary>A line longer than the screen wraps, and the bottom line scrolls the screen up.</summary>
    [Fact]
    public void Wraps_and_scrolls()
    {
        TerminalScreen screen = new(5, 2);

        screen.Feed("abcdefg\r\nxyz");

        Assert.Equal("fg", screen.Line(0));
        Assert.Equal("xyz", screen.Line(1));
    }

    /// <summary>The alternate screen of a full-screen program leaves the main screen as it was.</summary>
    [Fact]
    public void Keeps_the_main_screen_under_the_alternate_one()
    {
        TerminalScreen screen = new(10, 2);
        screen.Feed("main");

        screen.Feed($"{Esc}[?1049h{Esc}[Hother");
        Assert.Equal("other", screen.Line(0));
        screen.Feed($"{Esc}[?1049l");

        Assert.Equal("main", screen.Line(0));
    }

    /// <summary>A wide character takes two cells, and a color's parameters are not read as the faint attribute.</summary>
    [Fact]
    public void Counts_wide_characters_and_skips_colors()
    {
        TerminalScreen screen = new(10, 1);

        screen.Feed($"{Esc}[38;2;2;2;2m中a{Esc}[0m");

        Assert.Equal("中a", screen.Line(0, withFaint: false));
    }

    /// <summary>An empty field shows only a faint hint, which is not text typed.</summary>
    [Fact]
    public void Reads_an_empty_field()
    {
        Assert.Equal("", ClaudePromptField.Read(Field($"❯ {Esc}[2mTry \"fix lint errors\"{Esc}[22m")));
        Assert.Equal("", ClaudePromptField.Read(Field("❯ Try \"create a util logging.py that…\"")));
    }

    /// <summary>The text typed in the field, on one or several lines, without the prompt mark.</summary>
    [Fact]
    public void Reads_the_text_of_the_field()
    {
        Assert.Equal("parle moi", ClaudePromptField.Read(Field("❯ parle moi")));
        Assert.Equal("deux\nlignes", ClaudePromptField.Read(Field("❯ deux\r\n  lignes")));
    }

    /// <summary>In shell mode the field starts with « ! », which counts as text: a message would become a command.</summary>
    [Fact]
    public void Reads_the_shell_mode()
    {
        Assert.Equal("! cd /tmp", ClaudePromptField.Read(Field("!  cd /tmp")));
        Assert.Equal("!", ClaudePromptField.Read(Field("! ")));
    }

    /// <summary>
    /// The prompt Claude Code suggests after a turn is drawn faint in the empty field, as captured on Claude Code 2.1:
    /// it is the suggestion, and the field still reads as empty, so that a message sent replaces it.
    /// </summary>
    [Fact]
    public void Reads_the_suggested_prompt_of_an_empty_field()
    {
        TerminalScreen screen = Field($"❯\u00a0{Esc}[2mmeteo varennes sur 3 jours{Esc}[22m");

        Assert.Equal(("meteo varennes sur 3 jours", ""), (ClaudePromptField.Suggestion(screen), ClaudePromptField.Read(screen)));
    }

    /// <summary>
    /// A hint is not a suggestion, nor is the faint end of text typed, nor anything in shell mode; once Tab takes the
    /// suggestion it is drawn plain, as text typed.
    /// </summary>
    [Theory]
    [InlineData("❯ \u001b[2mTry \"fix lint errors\"\u001b[22m")]
    [InlineData("❯ \u001b[2mPress up to edit queued messages\u001b[22m")]
    [InlineData("❯ tapé \u001b[2mmeteo\u001b[22m")]
    [InlineData("! \u001b[2mls\u001b[22m")]
    [InlineData("❯ meteo varennes sur 3 jours")]
    [InlineData("❯ ")]
    public void Reads_no_suggestion_where_there_is_none(string rows)
    {
        Assert.Null(ClaudePromptField.Suggestion(Field(rows)));
    }

    /// <summary>Without a field between two rules, under a menu for instance, nothing is read.</summary>
    [Fact]
    public void Reads_no_field_under_a_menu()
    {
        TerminalScreen screen = new(40, 6);
        screen.Feed("Select model\r\n❯ 1. Default\r\n  2. Sonnet");

        Assert.Null(ClaudePromptField.Read(screen));
    }

    // A screen with Claude Code's field: a rule, the field's rows, a rule, the status line.
    private static TerminalScreen Field(string rows)
    {
        TerminalScreen screen = new(40, 8);
        screen.Feed($"{Esc}[3;1H{Rule}\r\n{rows}\r\n{Rule}\r\n  Opus 5.5 | high");
        return screen;
    }
}
