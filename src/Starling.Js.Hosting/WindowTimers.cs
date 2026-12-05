// SPDX-License-Identifier: Apache-2.0
using Starling.Loop;

namespace Starling.Js.Hosting;

/// <summary>
/// HTML "map of active timers" for one global. Ids are positive and shared by
/// <c>setTimeout</c> and <c>setInterval</c>. Each id maps to the loop handle of
/// its pending task, so a page cannot cancel a task it was never given.
/// </summary>
public sealed class WindowTimers(WebEventLoop loop)
{
    private readonly Dictionary<int, int> _active = [];
    private int _lastId;

    public int SetTimeout(Action callback, int timeoutMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var id = NextId();
        Start(id, callback, timeoutMilliseconds, repeat: false);
        return id;
    }

    public int SetInterval(Action callback, int timeoutMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var id = NextId();
        Start(id, callback, timeoutMilliseconds, repeat: true);
        return id;
    }

    /// <summary>Remove <paramref name="id"/> from the map. An unknown id does nothing.</summary>
    public void Clear(int id)
    {
        if (_active.Remove(id, out var handle))
        {
            loop.ClearTimeout(handle);
        }
    }

    private void Start(int id, Action callback, int timeoutMilliseconds, bool repeat)
    {
        var handle = 0;
        handle = loop.StartTimer(Run, timeoutMilliseconds);
        _active[id] = handle;

        void Run()
        {
            if (!IsCurrent(id, handle))
            {
                return;
            }

            callback();

            // The callback may have cleared this timer.
            if (!IsCurrent(id, handle))
            {
                return;
            }

            if (repeat)
            {
                Start(id, callback, timeoutMilliseconds, repeat: true);
            }
            else
            {
                _active.Remove(id);
            }
        }
    }

    private bool IsCurrent(int id, int handle) => _active.TryGetValue(id, out var current) && current == handle;

    private int NextId()
    {
        do
        {
            _lastId = _lastId == int.MaxValue ? 1 : _lastId + 1;
        }
        while (_active.ContainsKey(_lastId));

        return _lastId;
    }
}
