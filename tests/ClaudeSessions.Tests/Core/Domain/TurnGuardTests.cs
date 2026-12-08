using System;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Core.Domain;

/// <summary>Telling, from typing and turn times, whether a finished session's prompt is surely empty.</summary>
// category N/A §13.4 (malicious): the times come from the app's own clock and terminal; no trust boundary is crossed.
public sealed class TurnGuardTests
{
    private static readonly DateTimeOffset TurnStart = TestData.Now;
    private static readonly DateTimeOffset TurnEnd = TestData.Now + TimeSpan.FromMinutes(3);

    /// <summary>Nothing typed since the launch: the prompt is empty.</summary>
    [Fact]
    public void Allows_when_nothing_was_typed_since_the_launch()
    {
        bool allowed = TurnGuard.AllowsSleep(DateTimeOffset.MinValue, TurnStart, TurnEnd);

        Assert.True(allowed);
    }

    /// <summary>Nothing typed and no turn start seen: the prompt is still empty.</summary>
    [Fact]
    public void Allows_when_nothing_was_typed_and_no_turn_start_was_seen()
    {
        bool allowed = TurnGuard.AllowsSleep(DateTimeOffset.MinValue, null, TurnEnd);

        Assert.True(allowed);
    }

    /// <summary>The last typing is the send that started the turn: the prompt was emptied by it.</summary>
    [Fact]
    public void Allows_when_the_last_typing_started_the_turn()
    {
        bool allowed = TurnGuard.AllowsSleep(TurnStart - TimeSpan.FromMilliseconds(300), TurnStart, TurnEnd);

        Assert.True(allowed);
    }

    /// <summary>Typing long before a turn the session started on its own may still sit in the prompt.</summary>
    [Fact]
    public void Refuses_when_the_turn_started_long_after_the_last_typing()
    {
        bool allowed = TurnGuard.AllowsSleep(TurnStart - TimeSpan.FromSeconds(30), TurnStart, TurnEnd);

        Assert.False(allowed);
    }

    /// <summary>Exactly the send delay between typing and the turn start is too long to be the send.</summary>
    [Fact]
    public void Refuses_at_exactly_the_send_delay()
    {
        bool allowed = TurnGuard.AllowsSleep(TurnStart - TurnGuard.SendDelay, TurnStart, TurnEnd);

        Assert.False(allowed);
    }

    /// <summary>Typing during the turn is a draft.</summary>
    [Fact]
    public void Refuses_when_typing_happened_during_the_turn()
    {
        bool allowed = TurnGuard.AllowsSleep(TurnStart + TimeSpan.FromSeconds(10), TurnStart, TurnEnd);

        Assert.False(allowed);
    }

    /// <summary>Typing after the turn ended is a draft.</summary>
    [Fact]
    public void Refuses_when_typing_happened_after_the_turn()
    {
        bool allowed = TurnGuard.AllowsSleep(TurnEnd + TimeSpan.FromSeconds(1), TurnStart, TurnEnd);

        Assert.False(allowed);
    }

    /// <summary>Typing at the very instant the turn ended counts as after it.</summary>
    [Fact]
    public void Refuses_when_typing_happened_at_the_turn_end()
    {
        bool allowed = TurnGuard.AllowsSleep(TurnEnd, TurnStart, TurnEnd);

        Assert.False(allowed);
    }

    /// <summary>Typing without any seen turn start cannot be proven to be a send.</summary>
    [Fact]
    public void Refuses_typing_without_a_turn_start()
    {
        bool allowed = TurnGuard.AllowsSleep(TurnEnd - TimeSpan.FromSeconds(10), null, TurnEnd);

        Assert.False(allowed);
    }

    /// <summary>Without a seen turn end, the session is not known to be finished.</summary>
    [Fact]
    public void Refuses_without_a_turn_end()
    {
        bool allowed = TurnGuard.AllowsSleep(DateTimeOffset.MinValue, TurnStart, null);

        Assert.False(allowed);
    }

    /// <summary>A turn start later than the turn end belongs to a turn still running.</summary>
    [Fact]
    public void Refuses_when_the_turn_start_follows_the_turn_end()
    {
        bool allowed = TurnGuard.AllowsSleep(TurnEnd - TimeSpan.FromMilliseconds(500), TurnEnd + TimeSpan.FromSeconds(1), TurnEnd);

        Assert.False(allowed);
    }
}
