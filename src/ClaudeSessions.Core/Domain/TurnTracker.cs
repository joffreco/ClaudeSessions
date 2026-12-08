using System;
using System.Collections.Generic;

namespace ClaudeSessions.Core.Domain;

/// <summary>
/// Dates the turns of the sessions from the state marks of their titles, and the questions they ask, to
/// tell when ending a session cannot lose what the user was typing or a question left unanswered.
/// Titles without a mark are ignored. A question stays pending until the session works again after the
/// user typed something, since answering takes a key press.
/// </summary>
public sealed class TurnTracker
{
    private readonly Dictionary<TabId, bool> _idle = [];
    private readonly Dictionary<TabId, DateTimeOffset> _turnStarts = [];
    private readonly Dictionary<TabId, DateTimeOffset> _idleSince = [];
    private readonly Dictionary<TabId, DateTimeOffset> _questions = [];

    /// <summary>Records the last title a session gave its tab.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="title">Its last title.</param>
    /// <param name="now">When the title came.</param>
    /// <param name="lastTyping">Last write to the session that may have changed its prompt.</param>
    public void Observe(TabId tabId, SessionTitle title, DateTimeOffset now, DateTimeOffset lastTyping)
    {
        if (title.Status is null)
        {
            return;
        }
        bool idle = title.IsIdle;
        bool changed = !_idle.TryGetValue(tabId, out bool wasIdle) || wasIdle != idle;
        _idle[tabId] = idle;
        if (!idle && _questions.TryGetValue(tabId, out DateTimeOffset asked) && lastTyping > asked)
        {
            _questions.Remove(tabId);
        }
        if (changed)
        {
            (idle ? _idleSince : _turnStarts)[tabId] = now;
        }
    }

    /// <summary>Records that the session of a tab asks the user a question, watched or not.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="now">When it asked.</param>
    public void AskQuestion(TabId tabId, DateTimeOffset now)
    {
        _questions[tabId] = now;
    }

    /// <summary>Tells whether the session of a tab waits for the answer to a question.</summary>
    /// <param name="tabId">The tab.</param>
    /// <returns>True when it asked and has not worked since a key press of the user.</returns>
    public bool HasPendingQuestion(TabId tabId)
    {
        return _questions.ContainsKey(tabId);
    }

    /// <summary>Tells whether the session of a tab can be ended without losing a draft or a question.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="lastTyping">Last write that may have changed its prompt; <see cref="DateTimeOffset.MinValue"/> when none since its launch.</param>
    /// <returns>True when it waits for the user, asks nothing, and its prompt is surely empty.</returns>
    public bool AllowsSleep(TabId tabId, DateTimeOffset lastTyping)
    {
        if (!_idle.TryGetValue(tabId, out bool idle) || !idle || HasPendingQuestion(tabId))
        {
            return false;
        }
        DateTimeOffset? started = _turnStarts.TryGetValue(tabId, out DateTimeOffset start) ? start : null;
        DateTimeOffset? ended = _idleSince.TryGetValue(tabId, out DateTimeOffset end) ? end : null;
        return TurnGuard.AllowsSleep(lastTyping, started, ended);
    }

    /// <summary>Forgets a tab whose session ended, slept or was replaced.</summary>
    /// <param name="tabId">The tab.</param>
    public void Forget(TabId tabId)
    {
        _idle.Remove(tabId);
        _turnStarts.Remove(tabId);
        _idleSince.Remove(tabId);
        _questions.Remove(tabId);
    }
}
