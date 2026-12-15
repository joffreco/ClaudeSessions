using ClaudeSessions.Core.Domain;
using Xunit;

namespace ClaudeSessions.Tests.Core.Domain;

/// <summary>What each kind of tab's program can do.</summary>
public sealed class TabKindTraitsTests
{
    /// <summary>Claude Code records its session by hook, can be outdated, stops on Escape and rewinds.</summary>
    [Fact]
    public void Claude_code_has_the_claude_traits()
    {
        TabKindTraits traits = TabKindTraits.Of(TabKind.Claude);

        Assert.Same(TabKindTraits.Claude, traits);
        Assert.Equal("Claude", traits.ProgramName);
        Assert.True(traits.SessionRecordedByHook);
        Assert.True(traits.CanBeOutdated);
        Assert.False(traits.StopsWithInterrupt);
        Assert.True(traits.CanRewind);
        Assert.True(traits.HasStarCommands);
        Assert.False(traits.HasThread);
        Assert.True(traits.CanRefuseFilledField);
        Assert.Equal("/model", traits.ModelCommand);
        Assert.True(traits.RunsOwnerSkills);
        Assert.True(traits.TakesImages);
    }

    /// <summary>ollama-connector keeps its session, stops on Ctrl+C, has a thread and a ✦ menu, no rewind, skills nor images.</summary>
    [Fact]
    public void The_local_model_chat_has_its_own_traits()
    {
        TabKindTraits traits = TabKindTraits.Of(TabKind.Ollama);

        Assert.Same(TabKindTraits.Ollama, traits);
        Assert.Equal("Ollama", traits.ProgramName);
        Assert.False(traits.SessionRecordedByHook);
        Assert.False(traits.CanBeOutdated);
        Assert.True(traits.StopsWithInterrupt);
        Assert.False(traits.CanRewind);
        Assert.True(traits.HasStarCommands);
        Assert.True(traits.HasThread);
        Assert.Equal("fil", traits.ThreadAgentId);
        Assert.False(traits.CanRefuseFilledField);
        Assert.Equal("/modele", traits.ModelCommand);
        Assert.False(traits.RunsOwnerSkills);
        Assert.False(traits.TakesImages);
    }
}
