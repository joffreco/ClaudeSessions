using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Adapters;

/// <summary>Reading the dialogs the hook offers to Conversations, and handing it the answers.</summary>
public sealed class PermissionPromptFilesTests : IDisposable
{
    private static readonly TabId Tab = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"));
    private readonly TempFolder _folder = new();

    /// <summary>A question of Claude gives its questions and choices, several allowed or not.</summary>
    [Fact]
    public async Task Reads_a_question()
    {
        Request("""{"id":"r1","tool_name":"AskUserQuestion","tool_input":{"questions":[{"question":"Quelle couleur ?","header":"Couleur","options":[{"label":"Rouge","description":"Chaud"},{"label":"Bleu"}],"multiSelect":true}]}}""");

        PermissionPrompt? prompt = await new PermissionPromptFiles(_folder.Path).ReadAsync(Tab);

        Assert.NotNull(prompt);
        Assert.True(prompt.IsQuestion);
        ClaudeQuestion question = Assert.Single(prompt.Questions);
        Assert.Equal(("Quelle couleur ?", "Couleur", true), (question.Question, question.Header, question.MultiSelect));
        Assert.Equal([new QuestionOption("Rouge", "Chaud"), new QuestionOption("Bleu", "")], question.Options);
    }

    /// <summary>A tool's permission gives what it would run, why, and whether Claude Code offers to stop asking.</summary>
    [Fact]
    public async Task Reads_a_permission()
    {
        Request("""{"id":"r2","tool_name":"Bash","tool_input":{"command":"touch x","description":"Crée x"},"permission_suggestions":[{"type":"addRules"}]}""");

        PermissionPrompt? prompt = await new PermissionPromptFiles(_folder.Path).ReadAsync(Tab);

        Assert.NotNull(prompt);
        Assert.Equal(("r2", "Bash", "touch x", "Crée x", true, null), (prompt.Id, prompt.ToolName, prompt.Summary, prompt.Details, prompt.CanRemember, prompt.Plan));
        Assert.Empty(prompt.Questions);
    }

    /// <summary>A plan gives its Markdown.</summary>
    [Fact]
    public async Task Reads_a_plan()
    {
        Request("""{"id":"r3","tool_name":"ExitPlanMode","tool_input":{"plan":"# Plan\n1. Faire","planFilePath":"/p.md"},"permission_suggestions":null}""");

        PermissionPrompt? prompt = await new PermissionPromptFiles(_folder.Path).ReadAsync(Tab);

        Assert.True(prompt?.IsPlan);
        Assert.Equal("# Plan\n1. Faire", prompt?.Plan);
    }

    /// <summary>A live request blocks the messages; none, or one older than the hook's wait, does not.</summary>
    [Fact]
    public void Waits_only_while_a_recent_request_exists()
    {
        PermissionPromptFiles prompts = new(_folder.Path);
        Assert.False(prompts.IsWaiting(Tab));

        Request("""{"id":"r6","tool_name":"Bash","tool_input":{"command":"ls"}}""");
        Assert.True(prompts.IsWaiting(Tab));

        File.SetLastWriteTimeUtc(Path.Combine(_folder.Path, Tab + ".request.json"), DateTime.UtcNow - PermissionPromptFiles.MaxRequestAge - TimeSpan.FromMinutes(1));
        Assert.False(prompts.IsWaiting(Tab));
    }

    /// <summary>Without a request, or with a broken one, nothing waits.</summary>
    [Fact]
    public async Task Reads_nothing_without_a_valid_request()
    {
        PermissionPromptFiles files = new(_folder.Path);
        Assert.Null(await files.ReadAsync(Tab));

        Request("{not json");
        Assert.Null(await files.ReadAsync(Tab));
    }

    /// <summary>Answers to questions go back as the tool's input with its answers, as Claude Code expects them.</summary>
    [Fact]
    public void Answers_questions_through_the_tool_input()
    {
        JsonObject request = JsonNode.Parse("""{"id":"r1","tool_name":"AskUserQuestion","tool_input":{"questions":[{"question":"Q ?"}]}}""")!.AsObject();

        JsonObject decision = PermissionPromptFiles.DecisionOf(request, new PermissionAnswer("r1", true, Answers: new Dictionary<string, string> { ["Q ?"] = "Bleu" }));

        Assert.Equal("""{"behavior":"allow","updatedInput":{"questions":[{"question":"Q ?"}],"answers":{"Q ?":"Bleu"}}}""", decision.ToJsonString());
    }

    /// <summary>A refusal carries its message; remembering carries the rules Claude Code suggested.</summary>
    [Fact]
    public void Refuses_or_remembers()
    {
        JsonObject request = JsonNode.Parse("""{"id":"r2","tool_name":"Bash","tool_input":{},"permission_suggestions":[{"type":"addRules"}]}""")!.AsObject();

        JsonObject refusal = PermissionPromptFiles.DecisionOf(request, new PermissionAnswer("r2", false, "Pas ça"));
        Assert.Equal(("deny", "Pas ça"), ((string?)refusal["behavior"], (string?)refusal["message"]));
        Assert.Equal("""{"behavior":"allow","updatedPermissions":[{"type":"addRules"}]}""", PermissionPromptFiles.DecisionOf(request, new PermissionAnswer("r2", true, Remember: true)).ToJsonString());
    }

    /// <summary>An answer is written for the request that still waits, never for another one.</summary>
    [Fact]
    public void Answers_only_the_waiting_request()
    {
        Request("""{"id":"r2","tool_name":"Bash","tool_input":{"command":"ls"}}""");
        PermissionPromptFiles files = new(_folder.Path);

        Assert.False(files.Answer(Tab, new PermissionAnswer("old", true)));
        Assert.False(File.Exists(AnswerPath()));
        Assert.True(files.Answer(Tab, new PermissionAnswer("r2", true)));
        Assert.Equal("""{"id":"r2","decision":{"behavior":"allow"}}""", File.ReadAllText(AnswerPath()));
    }

    /// <summary>Deletes the folder.</summary>
    public void Dispose()
    {
        _folder.Dispose();
    }

    private void Request(string json)
    {
        File.WriteAllText(Path.Combine(_folder.Path, Tab + ".request.json"), json);
    }

    private string AnswerPath()
    {
        return Path.Combine(_folder.Path, Tab + ".answer.json");
    }
}
