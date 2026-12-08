using System;
using System.IO;
using System.Reflection;

namespace ClaudeSessions.Adapters;

/// <summary>
/// The assembly part of <c>--check-install</c> (<see cref="LaunchCheck"/>): loads every managed assembly of a folder, so
/// that install.ps1 learns before switching over whether Windows (Smart App Control) blocks one of them. Consignes runs
/// it on the installation folder, Conversations on its own subfolder.
/// </summary>
public static class InstallCheck
{
    /// <summary>Loads each assembly of the folder; a file that is not a managed assembly is skipped.</summary>
    /// <param name="folder">The folder whose <c>*.dll</c> files are loaded.</param>
    /// <param name="errors">Where the refused file and the reason are written.</param>
    /// <returns>0 when all load; 1 when one is blocked or unreadable.</returns>
    public static int Run(string folder, TextWriter errors)
    {
        foreach (string file in Directory.GetFiles(folder, "*.dll"))
        {
            try
            {
                Assembly.LoadFrom(file);
            }
            catch (BadImageFormatException)
            {
            }
            catch (Exception exception) when (exception is FileLoadException or IOException or UnauthorizedAccessException)
            {
                errors.WriteLine($"{Path.GetFileName(file)} : {exception.Message}");
                return 1;
            }
        }
        return 0;
    }
}
