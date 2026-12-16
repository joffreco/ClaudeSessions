using System;
using ClaudeSessions.Adapters.Bench;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Adapters;

/// <summary>The bench of second opinions of ollama-local, as the Banc panel reads it.</summary>
public sealed class BenchSourceTests : IDisposable
{
    private const string Answer =
        "{\"date\": \"2026-12-15T22:51:52-05:00\", \"model\": \"devstral-small-2:24b\", \"question\": \"cache\", \"answer\": \"Trois points.\", "
        + "\"seconds\": 875.8, \"load_s\": 0.0, \"prompt_tps\": 25.4, \"answer_tps\": 1.37, \"answer_tokens\": 1177}";

    private readonly TempFolder _folder = new();

    /// <summary>Deletes the folder.</summary>
    public void Dispose()
    {
        _folder.Dispose();
    }

    /// <summary>Each answer comes with its figures and the note matched by date, model and question.</summary>
    [Fact]
    public void Reads_the_answers_with_their_notes()
    {
        _folder.Write("reponses.jsonl", Answer + "\n"
            + "{\"date\": \"2026-12-15T23:01:37-05:00\", \"model\": \"devstral-small-2:24b\", \"question\": \"rappels\", \"error\": \"refused\"}\n");
        _folder.Write("notes.jsonl",
            "{\"date\": \"2026-12-15T22:51:52-05:00\", \"model\": \"devstral-small-2:24b\", \"question\": \"cache\", \"found\": [\"limite\"], "
            + "\"false_alarms\": [\"réseau\"], \"neutral\": [], \"order_ok\": false, \"score\": 2, \"comment\": \"Bien.\"}\n");

        BenchState state = new BenchSource(_folder.Path).Read();

        Assert.Null(state.Running);
        Assert.Equal(2, state.Answers.Count);
        BenchAnswer cache = state.Answers[0];
        Assert.Equal(("devstral-small-2:24b", "cache", "Trois points."), (cache.Model, cache.Question, cache.Answer));
        Assert.Equal((875.8, 0.0, 25.4, 1.37, 1177), (cache.Seconds!.Value, cache.LoadSeconds!.Value, cache.PromptTps!.Value, cache.AnswerTps!.Value, cache.AnswerTokens!.Value));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 22, 51, 52, TimeSpan.FromHours(-5)), cache.Date);
        Assert.Equal(2, cache.Note!.Score);
        Assert.Equal(["limite"], cache.Note.Found);
        Assert.Equal(["réseau"], cache.Note.FalseAlarms);
        Assert.False(cache.Note.OrderOk);
        Assert.Equal("Bien.", cache.Note.Comment);
        Assert.Equal("refused", state.Answers[1].Error);
        Assert.Null(state.Answers[1].Note);
    }

    /// <summary>The question under way shows with its model and start, until ollama-ask removes the file.</summary>
    [Fact]
    public void Reads_the_question_under_way()
    {
        _folder.Write("en-cours.json", "{\"model\": \"gemma4:e4b\", \"question\": \"rappels\", \"started\": \"2026-12-16T00:20:00-05:00\", \"pid\": 12}");

        BenchRunning running = new BenchSource(_folder.Path).Read().Running!;

        Assert.Equal(("gemma4:e4b", "rappels"), (running.Model, running.Question));
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 0, 20, 0, TimeSpan.FromHours(-5)), running.Started);
    }

    /// <summary>A line being written, a line that is not an answer, and a missing folder are not errors.</summary>
    [Fact]
    public void Skips_what_is_not_an_answer()
    {
        _folder.Write("reponses.jsonl", "[1]\n{\"model\": \"x\"}\n" + Answer + "\n{\"model\": \"qwen3:1.7b\", \"quest");
        _folder.Write("en-cours.json", "{\"model\": ");

        BenchState state = new BenchSource(_folder.Path).Read();

        Assert.Equal("cache", Assert.Single(state.Answers).Question);
        Assert.Null(state.Running);
        Assert.Empty(new BenchSource(_folder.File("absent")).Read().Answers);
    }
}
