// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;

namespace Starling.Js.Hosting.IndexedDb;

/// <summary>The event loop of one global that uses Indexed Database. The
/// script host implements it. Every call happens on that loop's thread, except
/// <see cref="QueueTask"/>.</summary>
public interface IIndexedDbEventLoop
{
    /// <summary>Queues a task on the database access task source. Any thread
    /// may call it, because another global's work queues tasks here. A global
    /// that has gone away drops the task.</summary>
    void QueueTask(Action task);

    /// <summary>Dispatches a trusted event, then performs a microtask checkpoint.
    /// Returns the legacy-output "did listeners throw" flag.</summary>
    bool Dispatch(EventTarget target, Event @event);

    /// <summary>Runs <paramref name="callback"/> at the end of the current
    /// microtask checkpoint, after every microtask queued before then.</summary>
    void AtEndOfMicrotaskCheckpoint(Action callback);
}
