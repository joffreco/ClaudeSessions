namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// When a key of the message field turns the voice typing of the system on or off, as Space does in Claude Code:
/// Space alone in the empty field turns it on, and Space again turns it off, the field no longer empty.
/// </summary>
public static class VoiceTypingKeys
{
    /// <summary>Tells whether a key press toggles voice typing.</summary>
    /// <param name="isSpace">True when the key is Space.</param>
    /// <param name="hasModifiers">True when Ctrl, Alt, Shift or the Windows key is held.</param>
    /// <param name="fieldIsEmpty">True when the field holds no text.</param>
    /// <param name="isOn">True when voice typing was last turned on.</param>
    /// <returns>True when the press toggles voice typing instead of typing a space.</returns>
    public static bool Toggles(bool isSpace, bool hasModifiers, bool fieldIsEmpty, bool isOn)
    {
        return isSpace && !hasModifiers && (isOn || fieldIsEmpty);
    }
}
