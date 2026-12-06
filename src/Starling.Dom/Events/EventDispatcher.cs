using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Starling.Dom.Events;

/// <summary>
/// Implements [DOM §2.9 Dispatching events](https://dom.spec.whatwg.org/#dispatching-events).
/// </summary>
internal static class EventDispatcher
{
    public static bool Dispatch(EventTarget target, Event @event)
    {
        Element? activationTarget = null;
        PreActivation preActivation = PreActivation.None.Instance;
        var clearTargets = false;
        @event.DispatchFlag = true;
        @event.ListenerThrew = false;
        try
        {
            var originalRelated = @event.DispatchRelatedTarget;
            var touches = @event.TouchTargets;
            var relatedTarget = ShadowIncluding.Retarget(originalRelated, target);
            if (!ReferenceEquals(target, relatedTarget) || ReferenceEquals(target, originalRelated))
            {
                var path = new List<EventPathEntry>();
                Append(path, target, target, relatedTarget, RetargetTouches(touches, target), slotInClosedTree: false);
                var isActivationEvent = HtmlActivation.IsActivationEvent(@event);
                if (isActivationEvent && target is Element element && HtmlActivation.HasActivationBehavior(element))
                {
                    activationTarget = element;
                }

                Node? slottable = target is Node targetNode && ShadowIncluding.AssignedSlot(targetNode) is not null
                    ? targetNode
                    : null;
                var slotInClosedTree = false;
                var parent = GetTheParent(target, @event, path);
                while (parent is not null)
                {
                    if (slottable is not null)
                    {
                        slottable = null;
                        if (parent is Node slot && slot.GetRootNode(default) is ShadowRoot { Mode: ShadowRootMode.Closed })
                        {
                            slotInClosedTree = true;
                        }
                    }

                    if (parent is Node parentNode && ShadowIncluding.AssignedSlot(parentNode) is not null)
                    {
                        slottable = parentNode;
                    }

                    relatedTarget = ShadowIncluding.Retarget(originalRelated, parent);
                    var touchTargets = RetargetTouches(touches, parent);

                    // [DOM] gives a window this case. Any parent that is not a node gets it too, so a non-node
                    // chain such as an IndexedDB request's keeps the original target, as in browsers.
                    if (parent is not Node node
                        || target is not Node targetInTree
                        || ShadowIncluding.IsInclusiveAncestor(targetInTree.GetRootNode(default), node))
                    {
                        if (isActivationEvent && @event.Bubbles && activationTarget is null && parent is Element candidate
                            && HtmlActivation.HasActivationBehavior(candidate))
                        {
                            activationTarget = candidate;
                        }

                        Append(path, parent, null, relatedTarget, touchTargets, slotInClosedTree);
                    }
                    else if (ReferenceEquals(parent, relatedTarget))
                    {
                        parent = null;
                    }
                    else
                    {
                        target = parent;
                        if (isActivationEvent && activationTarget is null && target is Element host
                            && HtmlActivation.HasActivationBehavior(host))
                        {
                            activationTarget = host;
                        }

                        Append(path, parent, target, relatedTarget, touchTargets, slotInClosedTree);
                    }

                    if (parent is not null)
                    {
                        parent = GetTheParent(parent, @event, path);
                    }

                    slotInClosedTree = false;
                }

                @event.Path = path;
                var clearTargetsEntry = path.FindLast(static entry => entry.ShadowAdjustedTarget is not null)!;
                clearTargets = IsInShadowTree(clearTargetsEntry.ShadowAdjustedTarget)
                    || IsInShadowTree(clearTargetsEntry.RelatedTarget)
                    || clearTargetsEntry.TouchTargets.Any(IsInShadowTree);

                if (activationTarget is not null)
                {
                    preActivation = HtmlActivation.LegacyPreActivation(activationTarget);
                }

                for (var i = path.Count - 1; i >= 0; i--)
                {
                    @event.EventPhase = path[i].ShadowAdjustedTarget is not null ? EventPhase.AtTarget : EventPhase.CapturingPhase;
                    Invoke(path, i, @event, capture: true);
                }

                for (var i = 0; i < path.Count; i++)
                {
                    if (path[i].ShadowAdjustedTarget is not null)
                    {
                        @event.EventPhase = EventPhase.AtTarget;
                    }
                    else if (!@event.Bubbles)
                    {
                        continue;
                    }
                    else
                    {
                        @event.EventPhase = EventPhase.BubblingPhase;
                    }

                    Invoke(path, i, @event, capture: false);
                }
            }
        }
        finally
        {
            // DOM §2.9 dispatch: reset eventPhase/currentTarget, clear the dispatch
            // flag, and unset the stop-propagation flags so the same event instance
            // can be dispatched again (canceled flag is preserved).
            @event.EventPhase = EventPhase.None;
            @event.CurrentTarget = null;
            @event.Path = [];
            @event.InvocationTargetInShadowTree = false;
            @event.DispatchFlag = false;
            @event.ClearPropagationFlags();
            if (clearTargets)
            {
                @event.Target = null;
                @event.DispatchRelatedTarget = null;
            }
        }

        // DOM §2.9 dispatch step 11: activation runs after the event is reset, so its listeners see a finished
        // event and may dispatch it again.
        if (activationTarget is not null)
        {
            if (@event.DefaultPrevented)
            {
                HtmlActivation.LegacyCanceledActivation(activationTarget, preActivation);
            }
            else
            {
                HtmlActivation.Activate(activationTarget, @event, preActivation);
            }
        }

        return !@event.DefaultPrevented;
    }

    // DOM "append to an event path".
    private static void Append(List<EventPathEntry> path, EventTarget invocationTarget, EventTarget? shadowAdjustedTarget,
        EventTarget? relatedTarget, IReadOnlyList<EventTarget> touchTargets, bool slotInClosedTree)
        => path.Add(new EventPathEntry
        {
            InvocationTarget = invocationTarget,
            ShadowAdjustedTarget = shadowAdjustedTarget,
            RelatedTarget = relatedTarget,
            TouchTargets = touchTargets,
            InvocationTargetInShadowTree = IsInShadowTree(invocationTarget),
            RootOfClosedTree = invocationTarget is ShadowRoot { Mode: ShadowRootMode.Closed },
            SlotInClosedTree = slotInClosedTree,
        });

    private static bool IsInShadowTree(EventTarget? target) => target is Node node && node.GetRootNode(default) is ShadowRoot;

    private static EventTarget[] RetargetTouches(IReadOnlyList<Touch> touches, EventTarget against)
    {
        var targets = new EventTarget[touches.Count];
        for (var i = 0; i < touches.Count; i++)
        {
            targets[i] = ShadowIncluding.Retarget(touches[i].OriginalTarget, against)!;
        }

        return targets;
    }

    // DOM "get the parent" for each kind of event target.
    private static EventTarget? GetTheParent(EventTarget target, Event @event, List<EventPathEntry> path)
    {
        switch (target)
        {
            case ShadowRoot root:
                return !@event.Composed && path[0].InvocationTarget is Node first && ReferenceEquals(first.GetRootNode(default), root)
                    ? null
                    : root.Host;
            case Document document:
                // A document without a browsing context has no window.
                return @event.Type == "load" ? null : document.WindowTarget;
            case Node node:
                return (EventTarget?)ShadowIncluding.AssignedSlot(node) ?? node.ParentNode;
            default:
                return target.GetTheParent();
        }
    }

    // DOM "invoke": the event's target is the nearest shadow-adjusted target at or before the entry.
    private static void Invoke(List<EventPathEntry> path, int index, Event @event, bool capture)
    {
        var entry = path[index];
        for (var i = index; i >= 0; i--)
        {
            if (path[i].ShadowAdjustedTarget is { } adjusted)
            {
                @event.Target = adjusted;
                break;
            }
        }

        @event.DispatchRelatedTarget = entry.RelatedTarget;
        var touches = @event.TouchTargets;
        for (var i = 0; i < touches.Count; i++)
        {
            touches[i].Target = entry.TouchTargets[i];
        }

        if (@event.PropagationStopped)
        {
            return;
        }

        @event.InvocationTargetInShadowTree = entry.InvocationTargetInShadowTree;
        InvokeListeners(entry.InvocationTarget, @event, capture);
    }

    // DOM "inner invoke": the capturing pass runs capture listeners and the bubbling pass the others.
    private static void InvokeListeners(EventTarget target, Event @event, bool capture)
    {
        @event.CurrentTarget = target;
        // Snapshot to allow add/remove during dispatch (spec: only listeners present at start are invoked).
        var listeners = target.ListenersSnapshot();
        var needsCompact = false;

        foreach (var entry in listeners)
        {
            if (entry.Removed)
            {
                continue;
            }

            if (entry.Type != @event.Type)
            {
                continue;
            }

            if (entry.Capture != capture)
            {
                continue;
            }

            if (entry.Once)
            {
                entry.Removed = true;
                needsCompact = true;
            }

            // DOM §2.9 inner invoke: set the in-passive-listener flag while a
            // passive listener runs so its preventDefault() is a no-op.
            @event.InPassiveListener = entry.Passive;
            try
            {
                entry.Listener(@event);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                @event.ListenerThrew = true;
                // A listener's own failure does not stop the dispatch. Host cancellation does: it ends the
                // session's script, so it propagates to the host.
                EventDispatcherLog.ListenerException(NullLogger.Instance, ex, @event.Type);
            }
            finally
            {
                @event.InPassiveListener = false;
            }

            if (@event.ImmediatePropagationStopped)
            {
                break;
            }
        }

        if (needsCompact)
        {
            target.CompactListeners();
        }
    }
}

internal static partial class EventDispatcherLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Event listener threw for event type '{EventType}'")]
    public static partial void ListenerException(ILogger logger, Exception ex, string eventType);
}
