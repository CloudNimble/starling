namespace Starling.Loop;

/// <summary>
/// Deterministic event loop core for tests/headless hosts. Microtasks drain
/// before timers; timers run once their due time is reached;
/// requestAnimationFrame callbacks fire once per <see cref="RunFrame(long)"/>;
/// idle callbacks run after them, in the time left before the next timer.
/// </summary>
public sealed class WebEventLoop
{
    private readonly PriorityQueue<TimerTask, TimerKey> _timers = new();
    private readonly Queue<Action> _microtasks = new();
    // rAF queue (CSS Animations 1 §3.5 / HTML §"run the animation frame callbacks"):
    // snapshotted at the top of RunFrame so callbacks scheduled *during* the
    // drain land in the queue for the *next* frame, not the current one.
    private readonly List<RafCallback> _animationCallbacks = new();
    // HTML "update the rendering" steps that run once, before the animation
    // frame callbacks of the next frame.
    private readonly List<Action> _renderingSteps = new();
    // requestIdleCallback §4: requests wait in the first list and move to the
    // second when an idle period starts, so a request made by an idle callback
    // waits for the next period.
    private readonly List<IdleCallback> _idleRequests = new();
    private readonly List<IdleCallback> _runnableIdleCallbacks = new();
    private long _nowMs;
    private int _nextTimerId = 1;
    private int _nextRafId = 1;
    private int _nextIdleCallbackId = 1;
    private readonly Func<long>? _clock;
    private long _sequence;

    private const int MaxIdlePeriodMilliseconds = 50;

    /// <summary>A loop whose clock moves only through <see cref="RunFrame"/>
    /// and <see cref="AdvanceBy"/>.</summary>
    public WebEventLoop()
    {
    }

    /// <summary>A loop whose clock follows <paramref name="clock"/>, in
    /// milliseconds. Timers measure their delay from the clock's time when
    /// they are set.</summary>
    public WebEventLoop(Func<long> clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    public long NowMilliseconds
    {
        get
        {
            SyncClock();
            return _nowMs;
        }
    }
    public int PendingTimerCount => _timers.Count;
    public int PendingMicrotaskCount => _microtasks.Count;
    /// <summary>Animation frame callbacks and rendering steps that wait for
    /// the next frame.</summary>
    public int PendingAnimationFrameCount => _animationCallbacks.Count + _renderingSteps.Count;
    public int PendingIdleCallbackCount => _idleRequests.Count + _runnableIdleCallbacks.Count;

    /// <summary>The HTML "update animations and send events" step of each
    /// frame, run with the frame time before the animation frame callbacks.
    /// Null when nothing animates.</summary>
    public Action<double>? UpdateAnimations { get; set; }

    /// <summary>The clock time at which the earliest pending timer is due, or
    /// null when no timer is pending.</summary>
    public long? NextTimerDueMilliseconds => _timers.TryPeek(out _, out var key) ? key.DueMilliseconds : null;

    public void QueueMicrotask(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _microtasks.Enqueue(callback);
    }

    public int SetTimeout(Action callback, int delayMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (delayMilliseconds < 0)
        {
            delayMilliseconds = 0;
        }

        SyncClock();
        var task = new TimerTask(_nextTimerId++, callback, Cancelled: false);
        _timers.Enqueue(task, new TimerKey(_nowMs + delayMilliseconds, _sequence++));
        return task.Id;
    }

    public bool ClearTimeout(int id)
    {
        var removed = false;
        var kept = new List<(TimerTask Task, TimerKey Key)>(_timers.Count);
        while (_timers.TryDequeue(out var task, out var key))
        {
            if (task.Id == id)
            {
                removed = true;
                continue;
            }
            kept.Add((task, key));
        }

        foreach (var (task, key) in kept)
        {
            _timers.Enqueue(task, key);
        }

        return removed;
    }

    /// <summary>Schedule <paramref name="callback"/> to fire on the next
    /// <see cref="RunFrame(long)"/>, receiving that frame's timestamp.
    /// Returns a handle usable with <see cref="CancelAnimationFrame(int)"/>.</summary>
    public int RequestAnimationFrame(Action<double> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var id = _nextRafId++;
        _animationCallbacks.Add(new RafCallback(id, callback, Cancelled: false));
        return id;
    }

    /// <summary>Run <paramref name="step"/> once in the next
    /// <see cref="RunFrame(long)"/>, before that frame's animation frame
    /// callbacks, as a step of HTML "update the rendering".</summary>
    public void QueueRenderingStep(Action step)
    {
        ArgumentNullException.ThrowIfNull(step);
        _renderingSteps.Add(step);
    }

    /// <summary>Cancel a pending rAF callback by handle. Returns true if a
    /// pending callback was found and removed (or marked cancelled).</summary>
    public bool CancelAnimationFrame(int handle)
    {
        for (var i = 0; i < _animationCallbacks.Count; i++)
        {
            if (_animationCallbacks[i].Id == handle)
            {
                _animationCallbacks[i] = _animationCallbacks[i] with { Cancelled = true };
                return true;
            }
        }
        return false;
    }

    /// <summary>Schedule <paramref name="callback"/> for the next idle period:
    /// the end of a <see cref="RunFrame(long)"/> that leaves time before the next
    /// timer. A positive <paramref name="timeoutMilliseconds"/> bounds the wait:
    /// once it elapses the callback runs after that frame's timers with
    /// <see cref="IdleDeadline.DidTimeout"/> set. Null or zero means no bound.
    /// Returns a handle usable with <see cref="CancelIdleCallback(int)"/>.</summary>
    public int RequestIdleCallback(Action<IdleDeadline> callback, int? timeoutMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var id = _nextIdleCallbackId++;
        long? timeoutAt = timeoutMilliseconds is > 0 ? _nowMs + timeoutMilliseconds.Value : null;
        _idleRequests.Add(new IdleCallback(id, callback, timeoutAt));
        return id;
    }

    /// <summary>Cancel a pending idle callback by handle. Returns true if one
    /// was removed.</summary>
    public bool CancelIdleCallback(int handle) =>
        _idleRequests.RemoveAll(c => c.Id == handle) + _runnableIdleCallbacks.RemoveAll(c => c.Id == handle) > 0;

    /// <summary>Run the earliest timer that is due at the current clock time,
    /// then drain microtasks. Returns false when no timer is due. A host that
    /// also runs other tasks calls it once per turn, so a timer that keeps
    /// rescheduling itself with no delay cannot starve those tasks.</summary>
    public bool RunNextDueTimer()
    {
        SyncClock();
        if (!_timers.TryPeek(out _, out var key) || key.DueMilliseconds > _nowMs)
        {
            return false;
        }

        _timers.Dequeue().Callback();
        DrainMicrotasks();
        return true;
    }

    private void SyncClock()
    {
        if (_clock is not null)
        {
            _nowMs = Math.Max(_nowMs, _clock());
        }
    }

    public void AdvanceBy(int milliseconds)
    {
        if (milliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(milliseconds), "Cannot move event-loop time backwards.");
        }

        RunFrame(_nowMs + milliseconds);
    }

    /// <summary>
    /// Advance the loop's monotonic clock to <paramref name="nowMs"/>, then
    /// run one "task + frame" cycle: drain microtasks, fire due timers (each
    /// followed by a microtask drain), run the idle callbacks whose timeout has
    /// elapsed, drain the rAF queue (snapshotted, so nested rAFs land on the
    /// *next* frame), drain microtasks once more, and run one idle period.
    /// All rAF callbacks in a single frame observe the same
    /// <paramref name="nowMs"/> timestamp — required by CSS Animations 1 §3.5
    /// for synchronized samples across animations in one frame.
    /// </summary>
    public void RunFrame(long nowMs)
    {
        if (nowMs < _nowMs)
        {
            throw new ArgumentOutOfRangeException(nameof(nowMs), "Cannot move event-loop time backwards.");
        }

        _nowMs = nowMs;
        RunUntilIdle();
        RunTimedOutIdleCallbacks();

        // HTML "update the rendering": update animations and send events, then
        // run the fullscreen steps, then the animation frame callbacks.
        if (UpdateAnimations is { } updateAnimations)
        {
            updateAnimations(nowMs);
            DrainMicrotasks();
        }

        if (_renderingSteps.Count > 0)
        {
            var steps = _renderingSteps.ToArray();
            _renderingSteps.Clear();
            foreach (var step in steps)
            {
                step();
                DrainMicrotasks();
            }
        }

        if (_animationCallbacks.Count > 0)
        {
            var snapshot = _animationCallbacks.ToArray();
            _animationCallbacks.Clear();
            var timestamp = (double)nowMs;
            foreach (var cb in snapshot)
            {
                if (cb.Cancelled)
                {
                    continue;
                }

                cb.Callback(timestamp);
                DrainMicrotasks();
            }
        }

        DrainMicrotasks();
        RunIdlePeriod();
    }

    public void RunUntilIdle()
    {
        DrainMicrotasks();
        while (_timers.TryPeek(out _, out var key) && key.DueMilliseconds <= _nowMs)
        {
            var task = _timers.Dequeue();
            task.Callback();
            DrainMicrotasks();
        }
    }

    // requestIdleCallback §5.3 "invoke idle callback timeout algorithm", earliest
    // timeout first.
    private void RunTimedOutIdleCallbacks()
    {
        if (PendingIdleCallbackCount == 0)
        {
            return;
        }

        while (NextTimedOutIdleCallback() is { } callback)
        {
            CancelIdleCallback(callback.Id);
            callback.Callback(new IdleDeadline(0, didTimeout: true));
            DrainMicrotasks();
        }
    }

    private IdleCallback? NextTimedOutIdleCallback()
    {
        IdleCallback? next = null;
        foreach (var callback in _runnableIdleCallbacks.Concat(_idleRequests))
        {
            if (callback.TimeoutAtMilliseconds <= _nowMs
                && (next is null || callback.TimeoutAtMilliseconds < next.Value.TimeoutAtMilliseconds))
            {
                next = callback;
            }
        }

        return next;
    }

    // requestIdleCallback §5.1 and §5.2: the idle period lasts until the next
    // timer is due, and no longer than MaxIdlePeriodMilliseconds. The clock
    // stands still during the period, so every runnable callback gets its turn.
    private void RunIdlePeriod()
    {
        if (PendingIdleCallbackCount == 0)
        {
            return;
        }

        var deadline = _nowMs + MaxIdlePeriodMilliseconds;
        if (_timers.TryPeek(out _, out var key) && key.DueMilliseconds < deadline)
        {
            deadline = key.DueMilliseconds;
        }

        if (deadline <= _nowMs)
        {
            return;
        }

        _runnableIdleCallbacks.AddRange(_idleRequests);
        _idleRequests.Clear();
        while (_runnableIdleCallbacks.Count > 0)
        {
            var callback = _runnableIdleCallbacks[0];
            _runnableIdleCallbacks.RemoveAt(0);
            callback.Callback(new IdleDeadline(deadline - _nowMs, didTimeout: false));
            DrainMicrotasks();
        }
    }

    private void DrainMicrotasks()
    {
        while (_microtasks.TryDequeue(out var callback))
        {
            callback();
        }
    }

    private readonly record struct TimerTask(int Id, Action Callback, bool Cancelled);

    private readonly record struct RafCallback(int Id, Action<double> Callback, bool Cancelled);

    private readonly record struct IdleCallback(int Id, Action<IdleDeadline> Callback, long? TimeoutAtMilliseconds);

    private readonly record struct TimerKey(long DueMilliseconds, long Sequence) : IComparable<TimerKey>
    {
        public int CompareTo(TimerKey other)
        {
            var byDue = DueMilliseconds.CompareTo(other.DueMilliseconds);
            return byDue != 0 ? byDue : Sequence.CompareTo(other.Sequence);
        }
    }
}
