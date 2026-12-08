using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ClaudeSessions.Core.Transcripts.Application;

/// <summary>
/// Images sent with a message: Claude Code reads an image from its path in the message, so each image is saved
/// in a WSL folder the sessions can read, then its path is added to the text. Claude Code then turns the path into
/// an attachment and records <c>[Image #1]</c> in the text instead.
/// </summary>
public static partial class ImagePrompt
{
    /// <summary>Adds the images' paths to a message, one per line after it, as Claude Code reads them.</summary>
    /// <param name="text">The message, possibly empty.</param>
    /// <param name="paths">The WSL paths of the images.</param>
    /// <returns>The message to send.</returns>
    public static string Append(string text, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return text;
        }
        string lines = string.Join("\n", paths);
        return text.Length == 0 ? lines : text + "\n\n" + lines;
    }

    /// <summary>Names a new image file, by its time and a random part, so that two images never share a name.</summary>
    /// <param name="now">The local time.</param>
    /// <param name="extension">The extension, with or without its dot, such as <c>png</c>.</param>
    /// <returns>The file name.</returns>
    public static string FileName(DateTime now, string extension)
    {
        return $"{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.{extension.TrimStart('.')}";
    }

    /// <summary>
    /// Tells an image's format from its first bytes, since a phone's picker may give a name without extension.
    /// </summary>
    /// <param name="data">The image file's bytes.</param>
    /// <returns>The extension, one Claude Code reads (png, jpg, gif, webp or bmp); null for anything else.</returns>
    public static string? ExtensionOf(ReadOnlySpan<byte> data)
    {
        return data switch
        {
            [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => "png",
            [0xFF, 0xD8, 0xFF, ..] => "jpg",
            [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] => "gif",
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => "webp",
            [(byte)'B', (byte)'M', ..] => "bmp",
            _ => null,
        };
    }

    /// <summary>
    /// Tells whether a prompt recorded in the transcript is the message sent: both sides are compared without their
    /// image marks and image paths, and with their spaces collapsed.
    /// </summary>
    /// <param name="recorded">The prompt as the transcript records it.</param>
    /// <param name="sent">The message as sent, image paths included.</param>
    /// <returns>True when they are the same message.</returns>
    public static bool SameMessage(string recorded, string sent)
    {
        return Normalize(recorded) == Normalize(sent);
    }

    private static string Normalize(string text)
    {
        string withoutImages = ImagePath().Replace(ImageMark().Replace(text, " "), " ");
        return Spaces().Replace(withoutImages, " ").Trim();
    }

    // Claude Code's mark, and the one the transcript reader puts for each image block.
    [GeneratedRegex(@"\[Image #\d+\]|\[image\]")]
    private static partial Regex ImageMark();

    [GeneratedRegex(@"(?im)^\s*\S*/\S+\.(?:png|jpe?g|gif|webp|bmp)\s*$")]
    private static partial Regex ImagePath();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
