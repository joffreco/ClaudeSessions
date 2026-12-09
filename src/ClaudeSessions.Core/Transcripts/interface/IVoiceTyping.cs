namespace ClaudeSessions.Core.Transcripts.Interfaces;

/// <summary>
/// The voice typing of the system, turned on and off for the user. The system does not tell whether it listens, so
/// the state is what was last asked.
/// </summary>
public interface IVoiceTyping
{
    /// <summary>Gets a value indicating whether voice typing was last turned on from here.</summary>
    bool IsOn { get; }

    /// <summary>Turns voice typing on, or off when it was on.</summary>
    void Toggle();

    /// <summary>Forgets that voice typing was on, when the system has stopped it by itself.</summary>
    void Forget();
}
