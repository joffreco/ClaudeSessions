using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// Reads what the program running in a tab draws on its terminal: its field, its suggestion, its dialogs. Each kind
/// of tab has its own, since each program draws its own screen; a program the app cannot read gets a reader that
/// finds nothing.
/// </summary>
public interface ISessionScreenReader
{
    /// <summary>Reads what the program's field holds.</summary>
    /// <param name="screen">The screen of the session.</param>
    /// <returns>The text typed; empty when nothing is; null when no field shows.</returns>
    string? PromptField(TerminalScreen screen);

    /// <summary>Reads the prompt the program suggests, faint, in its empty field.</summary>
    /// <param name="screen">The screen of the session.</param>
    /// <returns>The suggestion; null when the field holds text or shows none.</returns>
    string? PromptSuggestion(TerminalScreen screen);

    /// <summary>Finds the key that approves the plan the program shows in its last output.</summary>
    /// <param name="output">The last output of the session, escape sequences included.</param>
    /// <param name="autoMode">True for the choice that also turns the auto mode on.</param>
    /// <returns>The key; null when no plan dialog shows.</returns>
    char? PlanApprovalKey(string output, bool autoMode);

    /// <summary>The menu that takes the conversation back to an earlier message; null when the program has none.</summary>
    IRewindMenuReader? RewindMenu { get; }
}

/// <summary>Reads the menu a program offers to take its conversation back to an earlier message.</summary>
public interface IRewindMenuReader
{
    /// <summary>What to type, Enter included, to open the menu.</summary>
    string OpenCommand { get; }

    /// <summary>Tells whether the list of the messages shows.</summary>
    /// <param name="output">What the session wrote since the menu was asked for.</param>
    /// <returns>True once it shows.</returns>
    bool ListShown(string output);

    /// <summary>Tells whether the choices of what to restore show.</summary>
    /// <param name="output">What the session wrote since a message was chosen.</param>
    /// <returns>True once they show.</returns>
    bool ChoicesShown(string output);

    /// <summary>Tells whether the choices are offered for the given message.</summary>
    /// <param name="output">What the session wrote since a message was chosen.</param>
    /// <param name="prompt">The text of the message.</param>
    /// <returns>True when the menu names it.</returns>
    bool PointsAt(string output, string prompt);

    /// <summary>Finds the key of a restore among the choices.</summary>
    /// <param name="output">What the session wrote since a message was chosen.</param>
    /// <param name="mode">What to restore.</param>
    /// <returns>The key; null when the menu does not offer it.</returns>
    char? ChoiceKey(string output, RewindMode mode);
}
