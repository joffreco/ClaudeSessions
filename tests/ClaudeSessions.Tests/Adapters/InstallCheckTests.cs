using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using ClaudeSessions.Adapters;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Adapters;

/// <summary>Loading every assembly of a folder, as --check-install does before install.ps1 switches over.</summary>
public sealed class InstallCheckTests
{
    /// <summary>A folder whose assemblies all load passes.</summary>
    [Fact]
    public void Passes_when_every_assembly_loads()
    {
        using TempFolder folder = new();
        WriteAssembly(folder.File("Probe.dll"));
        StringWriter errors = new();

        int code = InstallCheck.Run(folder.Path, errors);

        Assert.Equal(0, code);
        Assert.Equal("", errors.ToString());
    }

    /// <summary>A .dll that is not a managed assembly, such as a native library, is skipped.</summary>
    [Fact]
    public void Skips_a_file_that_is_not_a_managed_assembly()
    {
        using TempFolder folder = new();
        folder.Write("conpty.dll", "not a managed assembly");

        int code = InstallCheck.Run(folder.Path, new StringWriter());

        Assert.Equal(0, code);
    }

    /// <summary>An assembly that cannot be read fails the check, and names the file.</summary>
    [Fact]
    public void Fails_and_names_an_assembly_that_cannot_be_read()
    {
        using TempFolder folder = new();
        string blocked = folder.File("Blocked.dll");
        WriteAssembly(blocked);
        StringWriter errors = new();

        int code;
        if (OperatingSystem.IsWindows())
        {
            using FileStream held = new(blocked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            code = InstallCheck.Run(folder.Path, errors);
        }
        else
        {
            File.SetUnixFileMode(blocked, UnixFileMode.None);
            code = InstallCheck.Run(folder.Path, errors);
            File.SetUnixFileMode(blocked, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        Assert.Equal(1, code);
        Assert.StartsWith("Blocked.dll : ", errors.ToString());
    }

    /// <summary>An empty folder has nothing to refuse.</summary>
    [Fact]
    public void Passes_an_empty_folder()
    {
        using TempFolder folder = new();

        Assert.Equal(0, InstallCheck.Run(folder.Path, new StringWriter()));
    }

    // category N/A: malicious — the folder is the app's own installation folder, written by install.ps1.

    // An assembly with a name of its own, so that loading it never meets one this process already loaded.
    private static void WriteAssembly(string path)
    {
        PersistedAssemblyBuilder builder = new(new AssemblyName("InstallCheckProbe" + Guid.NewGuid().ToString("N")), typeof(object).Assembly);
        ModuleBuilder module = builder.DefineDynamicModule("Probe");
        module.DefineType("Probe", TypeAttributes.Public).CreateType();
        builder.Save(path);
    }
}
