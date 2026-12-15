using System.Collections.Generic;
using ClaudeSessions.Core.Transcripts.Application;
using ClaudeSessions.Core.Transcripts.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Transcripts;

/// <summary>What a selection dragged across the texts of a conversation takes from each, and what it copies.</summary>
// category N/A (malicious): the places come from the mouse over the view, not from outside the app.
public sealed class SpanSelectionRulesTests
{
    private static readonly string[] Texts = ["Premier paragraphe", "Un item", "Second message", "Fin"];
    private static readonly int[] Messages = [0, 0, 1, 2];

    /// <summary>Dragged down, the first text is taken from the press, those between whole, the last up to the mouse.</summary>
    [Fact]
    public void Takes_the_texts_between_the_press_and_the_mouse()
    {
        IReadOnlyList<BlockSelection> parts = SpanSelectionRules.Ranges(new TextPoint(0, 8), new TextPoint(2, 6), Length);

        Assert.Equal([new BlockSelection(0, 8, 18), new BlockSelection(1, 0, 7), new BlockSelection(2, 0, 6)], parts);
    }

    /// <summary>Dragged up, the same texts are taken, from the top.</summary>
    [Fact]
    public void Takes_the_same_texts_when_dragged_up()
    {
        IReadOnlyList<BlockSelection> parts = SpanSelectionRules.Ranges(new TextPoint(2, 6), new TextPoint(0, 8), Length);

        Assert.Equal([new BlockSelection(0, 8, 18), new BlockSelection(1, 0, 7), new BlockSelection(2, 0, 6)], parts);
    }

    /// <summary>Within one text, the part between the press and the mouse, whichever comes first.</summary>
    [Fact]
    public void Takes_part_of_a_single_text()
    {
        IReadOnlyList<BlockSelection> parts = SpanSelectionRules.Ranges(new TextPoint(1, 6), new TextPoint(1, 3), Length);

        Assert.Equal([new BlockSelection(1, 3, 6)], parts);
    }

    /// <summary>A text from which nothing is taken, the press at its end, is left out.</summary>
    [Fact]
    public void Leaves_out_a_text_that_takes_nothing()
    {
        IReadOnlyList<BlockSelection> parts = SpanSelectionRules.Ranges(new TextPoint(0, 18), new TextPoint(2, 0), Length);

        Assert.Equal([new BlockSelection(1, 0, 7)], parts);
    }

    /// <summary>The press and the mouse at the same place take nothing.</summary>
    [Fact]
    public void Takes_nothing_without_a_move()
    {
        IReadOnlyList<BlockSelection> parts = SpanSelectionRules.Ranges(new TextPoint(1, 4), new TextPoint(1, 4), Length);

        Assert.Empty(parts);
    }

    /// <summary>A place past a text's end, or before its start, is brought back within it.</summary>
    [Fact]
    public void Keeps_the_places_within_the_texts()
    {
        IReadOnlyList<BlockSelection> parts = SpanSelectionRules.Ranges(new TextPoint(2, -5), new TextPoint(3, 99), Length);

        Assert.Equal([new BlockSelection(2, 0, 14), new BlockSelection(3, 0, 3)], parts);
    }

    /// <summary>An empty text between two others takes nothing and does not stop the selection.</summary>
    [Fact]
    public void Crosses_an_empty_text()
    {
        IReadOnlyList<BlockSelection> parts = SpanSelectionRules.Ranges(new TextPoint(0, 0), new TextPoint(2, 3), index => index == 1 ? 0 : Texts[index].Length);

        Assert.Equal([new BlockSelection(0, 0, 18), new BlockSelection(2, 0, 3)], parts);
    }

    /// <summary>The copy joins two texts of a message by a line, and two messages by a blank line.</summary>
    [Fact]
    public void Copies_the_texts_a_line_apart_and_the_messages_a_blank_line_apart()
    {
        IReadOnlyList<BlockSelection> parts = SpanSelectionRules.Ranges(new TextPoint(0, 8), new TextPoint(3, 3), Length);

        string text = SpanSelectionRules.Text(parts, index => Texts[index], index => Messages[index]);

        Assert.Equal("paragraphe\nUn item\n\nSecond message\n\nFin", text);
    }

    /// <summary>Nothing selected copies an empty text.</summary>
    [Fact]
    public void Copies_nothing_when_nothing_is_selected()
    {
        string text = SpanSelectionRules.Text([], index => Texts[index], index => Messages[index]);

        Assert.Equal("", text);
    }

    /// <summary>A text shorter than its part, as when it changed since the drag, copies what it still has.</summary>
    [Fact]
    public void Copies_what_a_shortened_text_still_has()
    {
        string text = SpanSelectionRules.Text([new BlockSelection(0, 5, 18)], _ => "Court", _ => 0);

        Assert.Equal("", text);
    }

    /// <summary>A long press selects the word under the finger, from its start to its end.</summary>
    [Theory]
    [InlineData(0, 0, 9)]
    [InlineData(4, 0, 9)]
    [InlineData(12, 10, 18)]
    [InlineData(20, 19, 20)]
    [InlineData(23, 21, 26)]
    public void Selects_the_word_pressed(int index, int start, int end)
    {
        Assert.Equal((start, end), SpanSelectionRules.Word("read_file numérote l'outil 74", index));
    }

    /// <summary>Just after a word, as at the end of a line, the press takes that word.</summary>
    [Fact]
    public void Selects_the_word_a_press_ends()
    {
        Assert.Equal((0, 7), SpanSelectionRules.Word("Bonjour !", 7));
        Assert.Equal((4, 9), SpanSelectionRules.Word("Fin passe", 9));
    }

    /// <summary>A press with no word around selects nothing.</summary>
    [Fact]
    public void Selects_nothing_between_signs()
    {
        Assert.Equal((5, 5), SpanSelectionRules.Word("a -- - b", 5));
        Assert.Equal((0, 0), SpanSelectionRules.Word("", 3));
    }

    private static int Length(int index)
    {
        return Texts[index].Length;
    }
}
