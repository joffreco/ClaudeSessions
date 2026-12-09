using ClaudeSessions.Core.Transcripts.Application;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>When Space in the message field toggles the system's voice typing instead of typing a space.</summary>
// category N/A §13.4 (malicious): the inputs are the state of a key press and of the field; no trust boundary is crossed.
public sealed class VoiceTypingKeysTests
{
    /// <summary>Space alone in the empty field turns voice typing on.</summary>
    [Fact]
    public void Space_in_the_empty_field_turns_it_on()
    {
        bool toggles = VoiceTypingKeys.Toggles(isSpace: true, hasModifiers: false, fieldIsEmpty: true, isOn: false);

        Assert.True(toggles);
    }

    /// <summary>Space turns it off again, whatever voice typing wrote meanwhile.</summary>
    [Fact]
    public void Space_turns_it_off_with_text_in_the_field()
    {
        bool toggles = VoiceTypingKeys.Toggles(isSpace: true, hasModifiers: false, fieldIsEmpty: false, isOn: true);

        Assert.True(toggles);
    }

    /// <summary>A space typed between words stays a space.</summary>
    [Fact]
    public void Space_between_words_types_a_space()
    {
        bool toggles = VoiceTypingKeys.Toggles(isSpace: true, hasModifiers: false, fieldIsEmpty: false, isOn: false);

        Assert.False(toggles);
    }

    /// <summary>Another key, or Space with a modifier, never toggles it.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Other_keys_never_toggle_it(bool isSpace, bool hasModifiers)
    {
        bool toggles = VoiceTypingKeys.Toggles(isSpace, hasModifiers, fieldIsEmpty: true, isOn: false);

        Assert.False(toggles);
    }

    /// <summary>Space with a modifier while voice typing is on leaves it on.</summary>
    [Fact]
    public void Space_with_a_modifier_leaves_it_on()
    {
        bool toggles = VoiceTypingKeys.Toggles(isSpace: true, hasModifiers: true, fieldIsEmpty: false, isOn: true);

        Assert.False(toggles);
    }
}
