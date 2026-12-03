// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;

namespace Starling.Js.Hosting;

public sealed class WindowPerformance
{
    private readonly Func<double> _now;

    public WindowPerformance(double timeOrigin, Func<double>? monotonicMilliseconds)
    {
        TimeOrigin = timeOrigin;
        if (monotonicMilliseconds is null)
        {
            var start = Stopwatch.GetTimestamp();
            _now = () => Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        else
        {
            _now = monotonicMilliseconds;
        }
    }

    public double TimeOrigin
    {
        get;
    }
    public double Now() => _now();
}
