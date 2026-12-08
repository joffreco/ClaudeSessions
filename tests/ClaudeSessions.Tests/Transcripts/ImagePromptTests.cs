using System;
using ClaudeSessions.Core.Transcripts.Application;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>The images sent with a message, as paths Claude Code reads.</summary>
public sealed class ImagePromptTests
{
    /// <summary>The paths come after the text, one per line, or alone when there is no text.</summary>
    [Fact]
    public void Appends_one_path_per_line()
    {
        string[] paths = ["/home/joff/.claude/session-images/a.png", "/home/joff/.claude/session-images/b.jpg"];

        Assert.Equal("Regarde\n\n/home/joff/.claude/session-images/a.png\n/home/joff/.claude/session-images/b.jpg", ImagePrompt.Append("Regarde", paths));
        Assert.Equal("/home/joff/.claude/session-images/a.png\n/home/joff/.claude/session-images/b.jpg", ImagePrompt.Append("", paths));
        Assert.Equal("Regarde", ImagePrompt.Append("Regarde", []));
    }

    /// <summary>The format comes from the first bytes, whatever the picker named the file.</summary>
    [Theory]
    [InlineData(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D }, "png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "jpg")]
    [InlineData(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9' }, "gif")]
    [InlineData(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P' }, "webp")]
    [InlineData(new byte[] { (byte)'B', (byte)'M', 0 }, "bmp")]
    [InlineData(new byte[] { 0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c' }, null)]
    [InlineData(new byte[] { }, null)]
    public void Tells_the_format_from_the_bytes(byte[] data, string? extension)
    {
        Assert.Equal(extension, ImagePrompt.ExtensionOf(data));
    }

    /// <summary>The recorded prompt, where Claude Code put image marks instead of the paths, is the message sent.</summary>
    [Fact]
    public void Recognizes_a_message_sent_with_images()
    {
        string sent = ImagePrompt.Append("Regarde ça", ["/home/joff/.claude/session-images/a.png"]);

        Assert.True(ImagePrompt.SameMessage("Regarde ça\n\n[Image #1]", sent));
        Assert.False(ImagePrompt.SameMessage("Autre chose [Image #1]", sent));
    }

    /// <summary>As the reader gives it, with a mark for the image block too, the prompt is still the message sent.</summary>
    [Fact]
    public void Recognizes_a_message_read_with_its_image_block()
    {
        string sent = ImagePrompt.Append("il se passe des trucs", ["/home/joff/.claude/session-images/20261206-005413-2a60bf.png"]);

        Assert.True(ImagePrompt.SameMessage("[Image #20]il se passe des trucs\n[image]", sent));
    }

    /// <summary>Two images named in the same second still get different names.</summary>
    [Fact]
    public void Names_two_images_apart()
    {
        DateTime now = new(2026, 11, 30, 21, 45, 0);

        Assert.NotEqual(ImagePrompt.FileName(now, "png"), ImagePrompt.FileName(now, ".png"));
        Assert.StartsWith("20261130-214500-", ImagePrompt.FileName(now, ".jpg"));
        Assert.EndsWith(".jpg", ImagePrompt.FileName(now, ".jpg"));
    }
}
