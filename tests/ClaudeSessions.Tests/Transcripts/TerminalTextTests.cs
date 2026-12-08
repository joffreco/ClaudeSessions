using System.Collections.Generic;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>A wide terminal screen made to fit a phone at a readable size.</summary>
public sealed class TerminalTextTests
{
    /// <summary>The blank rows on top go, the full-width rules shrink, and text pushed to the right comes back.</summary>
    [Fact]
    public void Fits_a_wide_screen_to_a_narrow_view()
    {
        TerminalView view = new(["", "   ", new string('─', 200), "❯ 1. Default (recommended)   Opus 5.5", "                                                       ● high · /effort", new string('─', 200)], 200);

        IReadOnlyList<string> lines = TerminalText.Compact(view);

        Assert.Equal([new string('─', 24), "❯ 1. Default (recommended)   Opus 5.5", "  ● high · /effort", new string('─', 24)], lines);
    }

    /// <summary>A long run of spaces after some text, which pushes the rest to the right edge, is cut short.</summary>
    [Fact]
    public void Cuts_long_runs_of_spaces_after_text()
    {
        IReadOnlyList<string> lines = TerminalText.Compact(new TerminalView(["  Smart 0%" + new string(' ', 120) + "auto mode on"], 200));

        Assert.Equal(["  Smart 0%   auto mode on"], lines);
    }
}
