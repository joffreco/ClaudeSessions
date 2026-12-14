using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ClaudeSessions.Adapters.Files;

/// <summary>
/// The changes of the files read from another computer: when one last differed from the read before, and a wait
/// that the computer ends as soon as one of them changes, so that a device need not read them again every second.
/// </summary>
public interface IFileChanges
{
    /// <summary>Gets when a read last found a file other than the read before it; the start until then.</summary>
    DateTimeOffset LastChange { get; }

    /// <summary>
    /// Waits until one of the files read lately changes on the computer, or until <paramref name="wait"/> has passed;
    /// a file read for the first time meanwhile is watched from then on.
    /// </summary>
    /// <param name="wait">The longest wait.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>Whether a file changed, or that the computer cannot watch them.</returns>
    /// <exception cref="IOException">The computer cannot be reached.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancel"/> ended the wait.</exception>
    Task<FileChange> WaitAsync(TimeSpan wait, CancellationToken cancel);
}

/// <summary>How a wait of <see cref="IFileChanges"/> ended.</summary>
public enum FileChange
{
    /// <summary>A file read lately changed.</summary>
    Changed,

    /// <summary>The wait passed without a change.</summary>
    Quiet,

    /// <summary>The computer cannot watch the files: an older ClaudeSessions.</summary>
    Unsupported,
}
