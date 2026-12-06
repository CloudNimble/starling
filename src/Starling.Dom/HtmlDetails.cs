// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>[HTML] §4.11.1 the details element's toggle event, which fires after its <c>open</c> attribute is added
/// or removed, whoever changed it.</summary>
internal static class HtmlDetails
{
    private static readonly ConditionalWeakTable<Element, PendingToggle> Pending = [];

    // [HTML] "queue a details toggle event task": a pending task keeps its old state and is replaced, so quick
    // changes fire one event.
    internal static void OpenChanged(Element details, bool wasOpen, bool isOpen)
    {
        if (wasOpen == isOpen || details.OwnerDocument is not { } document)
        {
            return;
        }

        var oldState = wasOpen ? "open" : "closed";
        if (Pending.TryGetValue(details, out var pending))
        {
            oldState = pending.OldState;
            pending.Cancelled = true;
        }

        var task = new PendingToggle(oldState);
        Pending.AddOrUpdate(details, task);
        var newState = isOpen ? "open" : "closed";
        var queued = HtmlPopover.TryQueueElementTask(document, () =>
        {
            if (task.Cancelled)
            {
                return;
            }

            Pending.Remove(details);
            details.DispatchEvent(new ToggleEvent("toggle") { OldState = task.OldState, NewState = newState, IsTrusted = true });
        });
        if (!queued)
        {
            Pending.Remove(details);
        }
    }

    private sealed class PendingToggle(string oldState)
    {
        public string OldState { get; } = oldState;

        public bool Cancelled { get; set; }
    }
}
