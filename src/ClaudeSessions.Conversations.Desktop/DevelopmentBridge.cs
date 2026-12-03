using System;
using System.Globalization;
using System.Threading;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Adapters.Transcripts;

namespace ClaudeSessions.Conversations.Desktop;

/// <summary>
/// For development: <c>--serve &lt;port&gt; &lt;folder&gt;</c> runs a bridge over the files this app would read,
/// with the certificates of a folder (made when missing), until stopped; a phone or an emulator can then be tried
/// without a new ClaudeSessions. Its commands go to the local pipe.
/// </summary>
internal static class DevelopmentBridge
{
    /// <summary>Runs the bridge when the command line asks for it.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="roots">The files to serve.</param>
    /// <returns>True when it ran, and the app should not start.</returns>
    public static bool RunIfAsked(string[] args, BridgeRoots roots)
    {
        int index = Array.IndexOf(args, "--serve");
        if (index < 0 || args.Length <= index + 2)
        {
            return false;
        }
        int port = int.Parse(args[index + 1], CultureInfo.InvariantCulture);
        using BridgeCertificates certificates = BridgeCertificates.LoadOrCreate(args[index + 2]);
        using SessionCommandPipe pipe = new();
        string images = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "session-images");
        using BridgeServer server = new(certificates, roots, pipe, images: new BridgeImages(images, images));
        server.Start(port);
        Console.WriteLine($"Bridge on port {server.Port}, certificates in {args[index + 2]}; Ctrl+C stops it.");
        using ManualResetEventSlim stop = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Set();
        };
        stop.Wait();
        return true;
    }
}
