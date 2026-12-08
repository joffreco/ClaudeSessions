using System;
using System.Globalization;
using System.IO;
using System.Threading;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Adapters;

/// <summary>
/// The journal of the messages Conversations sends, step by step: received, refused or typed, Enter pressed, and
/// what the terminal showed just after, so that a message lost on its way leaves a trace. One line per step in
/// <c>submit-trace.log</c>, next to the app's data; the file is started over once it passes 1 MB.
/// </summary>
public static class SubmitTrace
{
    private const long MaxBytes = 1024 * 1024;

    private static readonly Lock Gate = new();

    /// <summary>Gets the journal's path.</summary>
    public static string FilePath => Path.Combine(AppPaths.DataFolder, "submit-trace.log");

    /// <summary>Writes a step about a tab; a failure to write is ignored, the journal being a help only.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="step">What happened.</param>
    public static void Write(TabId tabId, string step)
    {
        string line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} tab={tabId.ToString()[..8]} {step.ReplaceLineEndings(" ")}{Environment.NewLine}");
        lock (Gate)
        {
            try
            {
                FileInfo file = new(FilePath);
                if (file.Exists && file.Length > MaxBytes)
                {
                    file.Delete();
                }
                File.AppendAllText(FilePath, line);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>A short excerpt of a message, for the journal.</summary>
    /// <param name="text">The message.</param>
    /// <returns>Its length and its first characters on one line.</returns>
    public static string Excerpt(string text)
    {
        string flat = text.ReplaceLineEndings(" ");
        return string.Create(CultureInfo.InvariantCulture, $"{text.Length} chars \"{(flat.Length > 60 ? flat[..60] + "…" : flat)}\"");
    }
}
