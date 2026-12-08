using ClaudeSessions.Core.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Core.Domain;

/// <summary>Cleaning the name the user gives a window.</summary>
public sealed class WindowNameTests
{
    /// <summary>§13.1: a plain name is kept as typed.</summary>
    [Fact]
    public void Keeps_a_plain_name()
    {
        Assert.Equal("Safety plan", WindowName.Normalize("Safety plan"));
    }

    /// <summary>§13.2: no name, an empty one or only spaces means the window has no name.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void Gives_no_name_for_nothing_typed(string? typed)
    {
        Assert.Null(WindowName.Normalize(typed));
    }

    /// <summary>§13.3: spaces around are dropped and runs of spaces inside become one.</summary>
    [Fact]
    public void Trims_and_collapses_spaces()
    {
        Assert.Equal("widget master", WindowName.Normalize("  widget    master  "));
    }

    /// <summary>§13.3: a name of exactly the longest length is kept whole.</summary>
    [Fact]
    public void Keeps_a_name_at_the_longest_length()
    {
        string name = new('a', WindowName.MaxLength);

        Assert.Equal(name, WindowName.Normalize(name));
    }

    /// <summary>§13.3: a longer name is cut at the longest length.</summary>
    [Fact]
    public void Cuts_a_name_past_the_longest_length()
    {
        Assert.Equal(new string('a', WindowName.MaxLength), WindowName.Normalize(new string('a', WindowName.MaxLength + 1)));
    }

    /// <summary>§13.4: a huge pasted text becomes a short name instead of filling the list.</summary>
    [Fact]
    public void Cuts_a_huge_pasted_text()
    {
        Assert.Equal(WindowName.MaxLength, WindowName.Normalize(new string('x', 1_000_000))?.Length);
    }

    /// <summary>§13.4: line breaks and control characters cannot break the list or the file onto several lines.</summary>
    [Fact]
    public void Turns_line_breaks_and_control_characters_into_spaces()
    {
        Assert.Equal("Safety plan rm", WindowName.Normalize("Safety\r\nplan\u0000\u001brm"));
    }

    /// <summary>§13.5: an emoji at the cut is kept whole or dropped, never split into half a character.</summary>
    [Fact]
    public void Never_splits_an_emoji_at_the_cut()
    {
        string name = new string('a', WindowName.MaxLength - 1) + "👍🏽" + "zz";

        Assert.Equal(new string('a', WindowName.MaxLength - 1) + "👍🏽", WindowName.Normalize(name));
    }

    /// <summary>§13.5: accents and non-Latin letters are kept as they are.</summary>
    [Fact]
    public void Keeps_accents_and_other_scripts()
    {
        Assert.Equal("Fenêtre d'été — 日本", WindowName.Normalize("Fenêtre d'été — 日本"));
    }

    /// <summary>§13.5: a space left at the end by the cut is dropped.</summary>
    [Fact]
    public void Drops_a_space_left_at_the_cut()
    {
        string name = new string('a', WindowName.MaxLength - 1) + " b";

        Assert.Equal(new string('a', WindowName.MaxLength - 1), WindowName.Normalize(name));
    }
}
