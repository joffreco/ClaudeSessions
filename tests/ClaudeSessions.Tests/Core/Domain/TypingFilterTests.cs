using ClaudeSessions.Core.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Core.Domain;

/// <summary>Telling whether what the terminal wrote may have changed the session's prompt.</summary>
// category N/A §13.4 (malicious): the writes come from the user's own keyboard and the app's terminal control, inside the user's session; no trust boundary is crossed, and any unreadable write already counts as typing.
public sealed class TypingFilterTests
{
    /// <summary>A typed letter changes the prompt.</summary>
    [Fact]
    public void A_letter_is_typing()
    {
        bool typing = TypingFilter.IsTyping("a");

        Assert.True(typing);
    }

    /// <summary>Pasted text between bracketed-paste markers changes the prompt.</summary>
    [Fact]
    public void A_bracketed_paste_is_typing()
    {
        bool typing = TypingFilter.IsTyping("\u001b[200~select 1\u001b[201~");

        Assert.True(typing);
    }

    /// <summary>Empty paste markers alone change nothing.</summary>
    [Fact]
    public void Empty_paste_markers_are_not_typing()
    {
        bool typing = TypingFilter.IsTyping("\u001b[200~\u001b[201~");

        Assert.False(typing);
    }

    /// <summary>Focus reports, sent when the user enters or leaves the tab, change nothing.</summary>
    /// <param name="data">The report.</param>
    [Theory]
    [InlineData("\u001b[I")]
    [InlineData("\u001b[O")]
    [InlineData("\u001b[O\u001b[I")]
    public void Focus_reports_are_not_typing(string data)
    {
        bool typing = TypingFilter.IsTyping(data);

        Assert.False(typing);
    }

    /// <summary>A key pressed in win32-input-mode changes the prompt.</summary>
    [Fact]
    public void A_win32_key_press_is_typing()
    {
        bool typing = TypingFilter.IsTyping("\u001b[65;30;97;1;0;1_");

        Assert.True(typing);
    }

    /// <summary>Enter pressed in win32-input-mode is typing too: it may only insert a line.</summary>
    [Fact]
    public void A_win32_enter_press_is_typing()
    {
        bool typing = TypingFilter.IsTyping("\u001b[13;28;13;1;0;1_");

        Assert.True(typing);
    }

    /// <summary>A key release in win32-input-mode changes nothing.</summary>
    [Fact]
    public void A_win32_key_release_is_not_typing()
    {
        bool typing = TypingFilter.IsTyping("\u001b[65;30;97;0;0;1_");

        Assert.False(typing);
    }

    /// <summary>A lone modifier pressed in win32-input-mode (Ctrl of a Ctrl+Tab, Alt, Windows, left or right variants) changes nothing.</summary>
    /// <param name="virtualKey">Virtual key code of the modifier.</param>
    [Theory]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(91)]
    [InlineData(162)]
    [InlineData(165)]
    public void A_win32_modifier_press_is_not_typing(int virtualKey)
    {
        bool typing = TypingFilter.IsTyping($"\u001b[{virtualKey};29;0;1;8;1_");

        Assert.False(typing);
    }

    /// <summary>A pasted or IME character without a virtual key is typing.</summary>
    [Fact]
    public void A_win32_record_without_virtual_key_but_with_a_character_is_typing()
    {
        bool typing = TypingFilter.IsTyping("\u001b[0;0;233;1;0;1_");

        Assert.True(typing);
    }

    /// <summary>A win32 record whose key-down field is missing or unreadable counts as typing, since a doubt must block.</summary>
    /// <param name="data">The record.</param>
    [Theory]
    [InlineData("\u001b[65;30;97_")]
    [InlineData("\u001b[65;30;97;x;0;1_")]
    [InlineData("\u001b[;30;97;1;0;1_")]
    public void An_unreadable_win32_record_is_typing(string data)
    {
        bool typing = TypingFilter.IsTyping(data);

        Assert.True(typing);
    }

    /// <summary>Answers of the terminal to the session's queries (cursor position, device attributes, colors) change nothing.</summary>
    /// <param name="data">The answer.</param>
    [Theory]
    [InlineData("\u001b[12;40R")]
    [InlineData("\u001b[?1;2c")]
    [InlineData("\u001b[>0;10;1c")]
    [InlineData("\u001b]11;rgb:0000/0000/0000\u0007")]
    [InlineData("\u001b]10;rgb:ffff/ffff/ffff\u001b\\")]
    public void Terminal_answers_are_not_typing(string data)
    {
        bool typing = TypingFilter.IsTyping(data);

        Assert.False(typing);
    }

    /// <summary>Mouse reports, the wheel included, change nothing: scrolling creates no draft.</summary>
    /// <param name="data">The report.</param>
    [Theory]
    [InlineData("\u001b[<64;10;5M")]
    [InlineData("\u001b[<0;10;5m")]
    public void Mouse_reports_are_not_typing(string data)
    {
        bool typing = TypingFilter.IsTyping(data);

        Assert.False(typing);
    }

    /// <summary>Escape alone, and Alt with a key, may change the prompt.</summary>
    /// <param name="data">The write.</param>
    [Theory]
    [InlineData("\u001b")]
    [InlineData("\u001bb")]
    public void Escape_and_alt_keys_are_typing(string data)
    {
        bool typing = TypingFilter.IsTyping(data);

        Assert.True(typing);
    }

    /// <summary>Arrow keys sent as plain sequences count as typing: Up recalls an earlier prompt.</summary>
    [Fact]
    public void An_arrow_key_is_typing()
    {
        bool typing = TypingFilter.IsTyping("\u001b[A");

        Assert.True(typing);
    }

    /// <summary>Ctrl+L, the redraw the app sends after a reconnection, counts as typing: a doubt must block.</summary>
    [Fact]
    public void A_control_character_is_typing()
    {
        bool typing = TypingFilter.IsTyping("\u000c");

        Assert.True(typing);
    }

    /// <summary>A neutral sequence followed by a character is typing.</summary>
    [Fact]
    public void A_character_after_a_neutral_sequence_is_typing()
    {
        bool typing = TypingFilter.IsTyping("\u001b[Ix");

        Assert.True(typing);
    }

    /// <summary>A write cut in the middle of a sequence counts as typing.</summary>
    /// <param name="data">The cut write.</param>
    [Theory]
    [InlineData("\u001b[")]
    [InlineData("\u001b[65;30")]
    [InlineData("\u001b]11;rgb:0000")]
    public void A_cut_sequence_is_typing(string data)
    {
        bool typing = TypingFilter.IsTyping(data);

        Assert.True(typing);
    }

    /// <summary>An empty write changes nothing.</summary>
    [Fact]
    public void An_empty_write_is_not_typing()
    {
        bool typing = TypingFilter.IsTyping("");

        Assert.False(typing);
    }

    /// <summary>An emoji made of a surrogate pair is typing.</summary>
    [Fact]
    public void An_emoji_is_typing()
    {
        bool typing = TypingFilter.IsTyping("😀");

        Assert.True(typing);
    }

    /// <summary>Focus parameters on an I or O sequence make it something else than a focus report.</summary>
    [Fact]
    public void A_focus_like_sequence_with_parameters_is_typing()
    {
        bool typing = TypingFilter.IsTyping("\u001b[2I");

        Assert.True(typing);
    }
}
