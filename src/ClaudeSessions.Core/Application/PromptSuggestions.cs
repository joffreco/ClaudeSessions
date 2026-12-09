using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Core.Application;

/// <summary>
/// The prompt Claude Code suggests in the empty field of each tab, as last read on its screen. A tab that works again
/// loses its suggestion at once, so that the previous turn's never shows after the next one.
/// </summary>
public sealed class PromptSuggestions
{
    private readonly Dictionary<TabId, string> _suggestions = [];

    /// <summary>Takes the suggestions just read on the screens of the waiting tabs.</summary>
    /// <param name="read">The suggestion of each waiting tab whose screen was read; null when its field shows none.</param>
    /// <returns>True when a suggestion appeared, changed or went.</returns>
    public bool Update(IReadOnlyDictionary<TabId, string?> read)
    {
        bool changed = false;
        foreach ((TabId tabId, string? suggestion) in read)
        {
            changed |= suggestion is null ? _suggestions.Remove(tabId) : Set(tabId, suggestion);
        }
        return changed;
    }

    /// <summary>The suggestion to publish for a tab, which only a waiting tab has.</summary>
    /// <param name="tabId">The tab.</param>
    /// <param name="mark">What the tab does now.</param>
    /// <returns>The suggestion, cut to <see cref="TabState.MaxSuggestionLength"/>; null when it works or shows none.</returns>
    public string? Shown(TabId tabId, TabMark mark)
    {
        if (mark != TabMark.Idle)
        {
            _suggestions.Remove(tabId);
            return null;
        }
        return _suggestions.TryGetValue(tabId, out string? suggestion) ? Cut(suggestion) : null;
    }

    /// <summary>Forgets the tabs no longer open.</summary>
    /// <param name="open">The tabs still open.</param>
    public void Keep(IReadOnlySet<TabId> open)
    {
        foreach (TabId gone in _suggestions.Keys.Where(tabId => !open.Contains(tabId)).ToList())
        {
            _suggestions.Remove(gone);
        }
    }

    /// <summary>Cuts a suggestion to <see cref="TabState.MaxSuggestionLength"/>, never inside a character.</summary>
    /// <param name="suggestion">The suggestion.</param>
    /// <returns>The suggestion, whole or cut.</returns>
    public static string Cut(string suggestion)
    {
        if (suggestion.Length <= TabState.MaxSuggestionLength)
        {
            return suggestion;
        }
        int end = TabState.MaxSuggestionLength;
        return char.IsHighSurrogate(suggestion[end - 1]) ? suggestion[..(end - 1)] : suggestion[..end];
    }

    private bool Set(TabId tabId, string suggestion)
    {
        if (_suggestions.TryGetValue(tabId, out string? before) && before == suggestion)
        {
            return false;
        }
        _suggestions[tabId] = suggestion;
        return true;
    }
}
