// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Runtime;

public sealed partial class JsRuntime
{
    private SharedEventLoop? _eventLoop;

    /// <summary>
    /// Makes this runtime share <paramref name="owner"/>'s event loop, as a frame's
    /// window shares its page's. A microtask checkpoint of either runs the jobs of
    /// every runtime on the loop, each in its own realm, until none is left.
    /// </summary>
    public void JoinEventLoop(JsRuntime owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        LeaveEventLoop();
        var loop = owner._eventLoop ??= new SharedEventLoop(owner);
        loop.Add(this);
        _eventLoop = loop;
        _scriptThread = owner._scriptThread;
    }

    /// <summary>Stops sharing an event loop, such as when a frame's window ends.</summary>
    public void LeaveEventLoop()
    {
        if (_eventLoop is { } loop)
        {
            loop.Remove(this);
            _eventLoop = null;
            _scriptThread = new ScriptThread();
        }
    }

    private void RunOwnCheckpoint()
    {
        var previous = Realm.ActiveVm;
        Realm.ActiveVm = previous ?? GetOrCreatePrimaryVm();
        try
        {
            DrainOwnMicrotasks();
        }
        finally
        {
            Realm.ActiveVm = previous;
        }
    }

    /// <summary>The runtimes of one HTML event loop. Only the thread that runs the
    /// loop touches it.</summary>
    private sealed class SharedEventLoop
    {
        private readonly List<JsRuntime> _runtimes = [];
        private bool _draining;

        public SharedEventLoop(JsRuntime owner) => _runtimes.Add(owner);

        public void Add(JsRuntime runtime)
        {
            if (!_runtimes.Contains(runtime))
            {
                _runtimes.Add(runtime);
            }
        }

        public void Remove(JsRuntime runtime) => _runtimes.Remove(runtime);

        // HTML "perform a microtask checkpoint": a checkpoint requested while one
        // runs is the same checkpoint.
        public void Checkpoint(JsRuntime caller)
        {
            if (_draining)
            {
                return;
            }

            _draining = true;
            try
            {
                // The caller's own end steps, such as rejection reports, run even with no jobs queued.
                caller.RunOwnCheckpoint();
                bool ran;
                do
                {
                    ran = false;
                    foreach (var runtime in _runtimes.ToArray())
                    {
                        if (runtime.Realm.Microtasks.PendingCount > 0)
                        {
                            ran = true;
                            runtime.RunOwnCheckpoint();

                            // Jobs left after a drain hit the realm's job limit. They run
                            // at the next checkpoint, so the host gets control back.
                            if (runtime.Realm.Microtasks.PendingCount > 0)
                            {
                                return;
                            }
                        }
                    }
                }
                while (ran);
            }
            finally
            {
                _draining = false;
            }
        }
    }
}
