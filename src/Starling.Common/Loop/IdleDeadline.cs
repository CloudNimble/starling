// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;

namespace Starling.Loop;

/// <summary>requestIdleCallback §4.3 — the deadline handed to one idle callback.</summary>
public sealed class IdleDeadline
{
    private readonly double _budgetMilliseconds;
    private readonly long _startTimestamp = Stopwatch.GetTimestamp();

    internal IdleDeadline(double budgetMilliseconds, bool didTimeout)
    {
        _budgetMilliseconds = budgetMilliseconds;
        DidTimeout = didTimeout;
    }

    /// <summary>True when the callback runs because its timeout elapsed, outside an idle period.</summary>
    public bool DidTimeout
    {
        get;
    }

    /// <summary>Milliseconds left in the idle period, never negative.</summary>
    /// <remarks>The loop's simulated clock stands still while a callback runs, so the
    /// budget is spent in wall-clock time. A callback that works until this reaches
    /// zero would otherwise never return.</remarks>
    public double TimeRemaining() =>
        Math.Max(0, _budgetMilliseconds - Stopwatch.GetElapsedTime(_startTimestamp).TotalMilliseconds);
}
