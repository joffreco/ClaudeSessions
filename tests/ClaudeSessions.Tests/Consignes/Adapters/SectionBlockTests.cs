using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Adapters.Consignes.Markdown;
using Xunit;

namespace ClaudeSessions.Tests.Consignes.Adapters;

/// <summary>Grouping a consigne's blocks under their headings, so that each section can be folded.</summary>
// category N/A §13.4 (malicious): consignes are Markdown written by Claude sessions on this machine; hostile Markdown is the reader's concern (MarkdownReaderTests).
public sealed class SectionBlockTests
{
    /// <summary>What precedes the first heading stays apart; a heading takes everything up to the next one of its level or higher, subsections nested.</summary>
    [Fact]
    public void GroupsUnderHeadings()
    {
        MarkdownDocument document = MarkdownReader.Read("intro\n\n# Essais\n\n## G1\n\nun\n\n### détail\n\ndeux\n\n## G2\n\ntrois\n\n# Fin");

        IReadOnlyList<MarkdownBlock> blocks = SectionBlock.Group(document.Blocks);

        Assert.Equal(3, blocks.Count);
        Assert.IsType<ParagraphBlock>(blocks[0]);
        SectionBlock essais = Assert.IsType<SectionBlock>(blocks[1]);
        Assert.Equal(["G1", "G2"], essais.Blocks.Cast<SectionBlock>().Select(section => section.Heading.Text));
        SectionBlock g1 = (SectionBlock)essais.Blocks[0];
        Assert.IsType<ParagraphBlock>(g1.Blocks[0]);
        Assert.Equal("détail", Assert.IsType<SectionBlock>(g1.Blocks[1]).Heading.Text);
        Assert.Empty(Assert.IsType<SectionBlock>(blocks[2]).Blocks);
    }

    /// <summary>A section's tasks include those of its subsections, nested lists and quotations, and nothing of the next section.</summary>
    [Fact]
    public void TasksCoverTheWholeSection()
    {
        MarkdownDocument document = MarkdownReader.Read("## G1\n\n- [ ] a\n  - [x] b\n- pas une tâche\n\n> - [ ] c\n\n### détail\n\n- [ ] d\n\n## G2\n\n- [ ] e");

        SectionBlock g1 = Assert.IsType<SectionBlock>(SectionBlock.Group(document.Blocks)[0]);

        Assert.Equal(["a", "b", "c", "d"], g1.Tasks().Select(task => task.Text));
    }

    /// <summary>A section without steps has no tasks.</summary>
    [Fact]
    public void SectionWithoutStepsHasNoTasks()
    {
        SectionBlock section = Assert.IsType<SectionBlock>(Assert.Single(SectionBlock.Group(MarkdownReader.Read("## Notes\n\ntexte").Blocks)));

        Assert.Empty(section.Tasks());
    }

    /// <summary>A body without any heading is left as it is.</summary>
    [Fact]
    public void LeavesABodyWithoutHeadingAsItIs()
    {
        MarkdownDocument document = MarkdownReader.Read("un\n\ndeux");

        IReadOnlyList<MarkdownBlock> blocks = SectionBlock.Group(document.Blocks);

        Assert.Equal(document.Blocks, blocks);
    }

    /// <summary>An empty body gives no block.</summary>
    [Fact]
    public void GroupsAnEmptyBodyIntoNothing()
    {
        IReadOnlyList<MarkdownBlock> blocks = SectionBlock.Group([]);

        Assert.Empty(blocks);
    }

    /// <summary>Headings that follow each other become sections side by side, each empty.</summary>
    [Fact]
    public void MakesEmptySectionsOfHeadingsWithoutBody()
    {
        MarkdownDocument document = MarkdownReader.Read("## A\n\n## B");

        IReadOnlyList<MarkdownBlock> blocks = SectionBlock.Group(document.Blocks);

        Assert.Equal(["A", "B"], blocks.Cast<SectionBlock>().Select(section => section.Heading.Text));
        Assert.All(blocks.Cast<SectionBlock>(), section => Assert.Empty(section.Blocks));
    }

    /// <summary>A heading that skips a level (# then ###) still nests under the higher one.</summary>
    [Fact]
    public void NestsAHeadingThatSkipsALevel()
    {
        MarkdownDocument document = MarkdownReader.Read("# Haut\n\n### Bas\n\ntexte");

        SectionBlock top = Assert.IsType<SectionBlock>(Assert.Single(SectionBlock.Group(document.Blocks)));

        Assert.Equal("Bas", Assert.IsType<SectionBlock>(Assert.Single(top.Blocks)).Heading.Text);
    }

    /// <summary>A higher heading after a deeper one closes the deeper section instead of nesting in it.</summary>
    [Fact]
    public void ClosesADeeperSectionAtAHigherHeading()
    {
        MarkdownDocument document = MarkdownReader.Read("### Bas\n\ntexte\n\n# Haut");

        IReadOnlyList<MarkdownBlock> blocks = SectionBlock.Group(document.Blocks);

        Assert.Equal(["Bas", "Haut"], blocks.Cast<SectionBlock>().Select(section => section.Heading.Text));
    }
}
