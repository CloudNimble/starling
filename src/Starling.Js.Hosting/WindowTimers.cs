// SPDX-License-Identifier: Apache-2.0
using Starling.Loop;

namespace Starling.Js.Hosting;

public sealed class WindowTimers(WebEventLoop loop)
{
    private readonly Dictionary<int, int> _intervals = [];

    public int SetTimeout(Action callback, int delayMilliseconds) => loop.SetTimeout(callback, delayMilliseconds);

    public int SetInterval(Action callback, int delayMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(callback);
        int id = 0;
        id = loop.SetTimeout(Fire, delayMilliseconds);
        _intervals.Add(id, id);
        return id;

        void Fire()
        {
            // Schedule first so the callback can cancel its next invocation using the original ID.
            _intervals[id] = loop.SetTimeout(Fire, delayMilliseconds);
            callback();
        }
    }

    public void Clear(int id) => loop.ClearTimeout(_intervals.Remove(id, out var current) ? current : id);
}
