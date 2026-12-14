namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>A key Conversations may press in a tab's terminal, as if the user pressed it there.</summary>
public enum SessionKey
{
    /// <summary>Escape: interrupts Claude while it works, cancels a question, an approval or a menu.</summary>
    Escape,

    /// <summary>
    /// Empties the field of Claude Code, as Escape twice does when it holds text; nothing when it is empty, since
    /// Escape twice on an empty field opens the rewind menu. Refused while Claude works, which Escape would stop.
    /// </summary>
    ClearField,

    /// <summary>The up arrow, to move in a menu.</summary>
    Up,

    /// <summary>The down arrow, to move in a menu.</summary>
    Down,

    /// <summary>The left arrow.</summary>
    Left,

    /// <summary>The right arrow.</summary>
    Right,

    /// <summary>Enter, to choose in a menu.</summary>
    Enter,

    /// <summary>Tab, to go from one part of a menu to the next.</summary>
    Tab,

    /// <summary>Shift and Tab, to go back to the previous part of a menu.</summary>
    ShiftTab,

    /// <summary>Backspace, to erase in a menu's filter.</summary>
    Backspace,
    /// <summary>Ctrl+C, which interrupts the local model of a Ministral tab, as Escape does Claude.</summary>
    Interrupt,
}
