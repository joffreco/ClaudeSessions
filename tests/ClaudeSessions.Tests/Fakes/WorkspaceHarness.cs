using ClaudeSessions.Core.Application;
using ClaudeSessions.Core.Domain;
using Microsoft.Extensions.Time.Testing;

namespace ClaudeSessions.Tests.Fakes;

/// <summary>A workspace service wired to in-memory fakes, on a fixed clock.</summary>
public sealed class WorkspaceHarness
{
    /// <summary>Directory of the first tab of a new window.</summary>
    public const string DefaultCwd = "/home/joff/Sources";

    /// <summary>Creates the harness around a saved workspace.</summary>
    /// <param name="saved">The workspace the store returns.</param>
    public WorkspaceHarness(Workspace saved)
    {
        Store = new InMemoryWorkspaceStore(saved);
        Source = new FakeTabSessionSource();
        FakeTimeProvider clock = new(TestData.Now);
        Service = new WorkspaceService(
            Store,
            Source,
            new SessionSynchronizer(Source, clock, SessionSynchronizer.DefaultTimeout),
            new SequentialIdGenerator(),
            clock,
            DefaultCwd);
    }

    /// <summary>The store.</summary>
    public InMemoryWorkspaceStore Store { get; }

    /// <summary>The session source.</summary>
    public FakeTabSessionSource Source { get; }

    /// <summary>The service under test.</summary>
    public WorkspaceService Service { get; }

    /// <summary>Creates a harness whose service has loaded the given windows, with the save counter reset.</summary>
    /// <param name="windows">The saved windows; at least one is open.</param>
    /// <returns>The harness.</returns>
    public static WorkspaceHarness Loaded(params SessionWindow[] windows)
    {
        WorkspaceHarness harness = new(new Workspace(windows, []));
        harness.Service.Load();
        harness.Store.ResetCount();
        return harness;
    }
}
