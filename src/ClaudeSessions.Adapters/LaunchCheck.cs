using System;

namespace ClaudeSessions.Adapters;

/// <summary>
/// <c>--check-install</c>: install.ps1 starts each executable with this argument to learn, before switching over,
/// whether Windows (Smart App Control) lets it start. ClaudeSessions and Conversations exit at once; Consignes also
/// loads every assembly of the folder.
/// </summary>
public static class LaunchCheck
{
    /// <summary>The argument that runs the check instead of the app.</summary>
    public const string Argument = "--check-install";

    /// <summary>Tells whether the command line asks for the check.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>True when <see cref="Argument"/> is present.</returns>
    public static bool IsRequested(string[] args)
    {
        return Array.IndexOf(args, Argument) >= 0;
    }
}
