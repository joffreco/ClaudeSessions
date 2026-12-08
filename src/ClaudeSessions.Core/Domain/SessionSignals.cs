using System;
using System.Collections.Generic;

namespace ClaudeSessions.Core.Domain;

/// <summary>
/// What the sessions of the tabs signal: the state mark of their last title, the turns it dates, the
/// questions the hook reports, and the attention each tab asks of the user.
/// </summary>
public sealed class SessionSignals
{
    private readonly Dictionary<TabId, SessionTitle> _statuses = [];
    private readonly AttentionTracker _attention = new();
    private readonly TurnTracker _turns = new();

    /// <summary>Records the last title a session gave its tab.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="title">Its last title.</param>
    /// <param name="now">When the title came.</param>
    /// <param name="lastTyping">Last write to the session that may have changed its prompt.</param>
    /// <param name="watched">True when the user sees the tab right now.</param>
    /// <returns>True when the session just finished working unwatched, so that the taskbar may need a badge.</returns>
    public bool OnTitle(TabId tabId, SessionTitle title, DateTimeOffset now, DateTimeOffset lastTyping, bool watched)
    {
        _statuses[tabId] = title;
        _turns.Observe(tabId, title, now, lastTyping);
        return _attention.Observe(tabId, title, watched);
    }

    /// <summary>Records that the session of a tab asks for an approval.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="now">When it asked.</param>
    /// <param name="watched">True when the user sees the tab right now.</param>
    /// <returns>True when the tab now waits for an approval nobody saw being asked.</returns>
    public bool OnApprovalRequested(TabId tabId, DateTimeOffset now, bool watched)
    {
        _turns.AskQuestion(tabId, now);
        return _attention.RequestApproval(tabId, watched);
    }

    /// <summary>Records that the user sees the tab, which ends the wait it signalled.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when the tab waited for the user.</returns>
    public bool Seen(TabId tabId)
    {
        return _attention.Seen(tabId);
    }

    /// <summary>The last title of a tab's session.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>The title, or null when none came since its launch.</returns>
    public SessionTitle? StatusOf(TabId tabId)
    {
        return _statuses.GetValueOrDefault(tabId);
    }

    /// <summary>Tells whether the session of a tab waits for the user, by the mark of its last title.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when its last title carries the idle mark.</returns>
    public bool WaitsForUser(TabId tabId)
    {
        return StatusOf(tabId)?.IsIdle == true;
    }

    /// <summary>Tells whether the session of a tab works, by the mark of its last title.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when its last title carries a mark other than the idle one.</returns>
    public bool IsWorking(TabId tabId)
    {
        return StatusOf(tabId) is SessionTitle status && status.Status is not null && !status.IsIdle;
    }

    /// <summary>Tells whether a tab waits for the user to look at it.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when it finished working unwatched or asks for an approval.</returns>
    public bool IsWaiting(TabId tabId)
    {
        return _attention.IsWaiting(tabId);
    }

    /// <summary>Tells whether the session of a tab asks for an approval nobody gave yet.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when it does.</returns>
    public bool AsksApproval(TabId tabId)
    {
        return _attention.AttentionOf(tabId) == TabAttention.Approval;
    }

    /// <summary>What a tab expects from the user.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>Its attention.</returns>
    public TabAttention AttentionOf(TabId tabId)
    {
        return _attention.AttentionOf(tabId);
    }

    /// <summary>Tells whether the session of a tab can end without losing a draft or a question.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="lastTyping">Last write that may have changed its prompt.</param>
    /// <returns>True when it waits for the user, asks nothing, and its prompt is surely empty.</returns>
    public bool AllowsEnding(TabId tabId, DateTimeOffset lastTyping)
    {
        return _turns.AllowsSleep(tabId, lastTyping);
    }

    /// <summary>Forgets the title and the turns of a session that was put to sleep; the attention of its tab stays.</summary>
    /// <param name="tabId">The tab.</param>
    public void ForgetSession(TabId tabId)
    {
        _statuses.Remove(tabId);
        _turns.Forget(tabId);
    }

    /// <summary>Forgets everything about a tab: its session was replaced, failed, or the tab is gone.</summary>
    /// <param name="tabId">The tab.</param>
    public void Forget(TabId tabId)
    {
        ForgetSession(tabId);
        _attention.Forget(tabId);
    }
}
