using System.Collections.Generic;
using System.Linq;

namespace ClaudeSessions.Adapters.Consignes.Markdown;

/// <summary>A heading with what follows it up to the next heading of the same or a higher level, so that it can be folded.</summary>
/// <param name="Heading">The heading.</param>
/// <param name="Blocks">What follows it, its subsections already grouped.</param>
public sealed record SectionBlock(HeadingBlock Heading, IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock
{
    /// <summary>Groups a body's blocks under their headings; what comes before the first heading stays as it is.</summary>
    /// <param name="blocks">The body's blocks.</param>
    /// <returns>The blocks, each heading turned into a section.</returns>
    public static IReadOnlyList<MarkdownBlock> Group(IReadOnlyList<MarkdownBlock> blocks)
    {
        List<MarkdownBlock> grouped = [];
        int index = 0;
        while (index < blocks.Count)
        {
            if (blocks[index] is HeadingBlock heading)
            {
                int end = EndOf(blocks, index + 1, heading.Level);
                grouped.Add(new SectionBlock(heading, Group(blocks.Skip(index + 1).Take(end - index - 1).ToList())));
                index = end;
            }
            else
            {
                grouped.Add(blocks[index]);
                index++;
            }
        }
        return grouped;
    }

    /// <summary>The tasks inside the section, its subsections, lists and quotations included.</summary>
    /// <returns>The tasks, in reading order.</returns>
    public IReadOnlyList<ListItemBlock> Tasks()
    {
        List<ListItemBlock> tasks = [];
        AddTasks(tasks, Blocks);
        return tasks;
    }

    private static int EndOf(IReadOnlyList<MarkdownBlock> blocks, int from, int level)
    {
        int index = from;
        while (index < blocks.Count && !(blocks[index] is HeadingBlock next && next.Level <= level))
        {
            index++;
        }
        return index;
    }

    private static void AddTasks(List<ListItemBlock> tasks, IEnumerable<MarkdownBlock> blocks)
    {
        foreach (MarkdownBlock block in blocks)
        {
            switch (block)
            {
                case SectionBlock section:
                    AddTasks(tasks, section.Blocks);
                    break;
                case QuoteBlock quote:
                    AddTasks(tasks, quote.Blocks);
                    break;
                case ListBlock list:
                    AddItemTasks(tasks, list.Items);
                    break;
            }
        }
    }

    private static void AddItemTasks(List<ListItemBlock> tasks, IEnumerable<ListItemBlock> items)
    {
        foreach (ListItemBlock item in items)
        {
            if (item.TaskIndex is not null)
            {
                tasks.Add(item);
            }
            AddTasks(tasks, item.Blocks);
        }
    }
}
