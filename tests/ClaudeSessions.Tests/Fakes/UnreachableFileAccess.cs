using System.IO;
using ClaudeSessions.Adapters.Files;

namespace ClaudeSessions.Tests.Fakes;

/// <summary>Files out of reach, as through a bridge that stopped answering: every operation throws an <see cref="IOException"/>.</summary>
internal sealed class UnreachableFileAccess : IFileAccess
{
    /// <inheritdoc />
    public FileSlice? Read(string path, long offset, int maxLength)
    {
        throw new IOException("The computer does not answer.");
    }

    /// <inheritdoc />
    public string? Find(string directory, string name)
    {
        throw new IOException("The computer does not answer.");
    }

    /// <inheritdoc />
    public void Delete(string path)
    {
        throw new IOException("The computer does not answer.");
    }
}
