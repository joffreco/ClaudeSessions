using System.Collections.Generic;

namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>Where an update of the apps asked from Conversations stands.</summary>
public enum UpdateState
{
    /// <summary>No update was asked since ClaudeSessions started.</summary>
    Idle,

    /// <summary>ClaudeSessions pulls the repository and compares commits.</summary>
    Checking,

    /// <summary>The installed version is the repository's.</summary>
    UpToDate,

    /// <summary>Another version is there, waiting for the user's yes.</summary>
    Available,

    /// <summary>The new version is being compiled.</summary>
    Building,

    /// <summary>The installer started: ClaudeSessions quits, and comes back as the new version.</summary>
    Installing,

    /// <summary>The check, the build or the installer failed; the apps keep their version.</summary>
    Failed,

    /// <summary>This installation does not come from a WSL repository, which the update needs.</summary>
    NotFromRepo,
}

/// <summary>Where an update of the apps asked from Conversations stands, with what the user needs to say yes.</summary>
/// <param name="State">The step.</param>
/// <param name="Head">The commit the update would install.</param>
/// <param name="Changes">The subjects of the commits missing from the installed version.</param>
/// <param name="UncommittedFiles">How many files of the repository are changed and not committed; the update installs them too.</param>
/// <param name="BusySessions">The titles of the tabs whose session works, whose turn the update would interrupt.</param>
/// <param name="Detail">Why it failed, the end of the build's output for instance; empty otherwise.</param>
public sealed record UpdateStatus(UpdateState State, string Head, IReadOnlyList<string> Changes, int UncommittedFiles, IReadOnlyList<string> BusySessions, string Detail)
{
    /// <summary>A step with nothing more to tell.</summary>
    /// <param name="state">The step.</param>
    /// <param name="detail">Why it failed, if it did.</param>
    /// <returns>The status.</returns>
    public static UpdateStatus Of(UpdateState state, string detail = "") => new(state, "", [], 0, [], detail);
}
