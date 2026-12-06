// SPDX-License-Identifier: Apache-2.0
namespace Starling.JsEngineBench;

/// <summary>
/// The largest working set of the process seen while it runs. The runtime's
/// own peak counter reads zero on macOS, so a timer samples the current one.
/// </summary>
public sealed class PeakMemory : IDisposable
{
    private readonly Timer _timer;
    private long _peak;

    public PeakMemory()
    {
        _timer = new Timer(_ => Sample(), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(5));
    }

    /// <summary>Bytes.</summary>
    public long Peak
    {
        get
        {
            Sample();
            return Interlocked.Read(ref _peak);
        }
    }

    private void Sample()
    {
        var now = Environment.WorkingSet;
        var seen = Interlocked.Read(ref _peak);
        while (now > seen)
        {
            var previous = Interlocked.CompareExchange(ref _peak, now, seen);
            if (previous == seen)
            {
                return;
            }

            seen = previous;
        }
    }

    public void Dispose() => _timer.Dispose();
}
