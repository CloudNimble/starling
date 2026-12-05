// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>DOM §4.2.2.5 "signal a slot change" and the <c>slotchange</c> events
/// that the mutation observer microtask fires for the signal slots.</summary>
public static class SlotChangeSignals
{
    private static readonly ConditionalWeakTable<Document, SignalSlots> States = new();
    private static readonly ConditionalWeakTable<ShadowRoot, Dictionary<Element, Node[]>> Signaled = new();

    /// <summary>Lets <paramref name="document"/> fire <c>slotchange</c>.
    /// <paramref name="queueMicrotask"/> queues a job on the document's microtask
    /// queue. Slots in a document without a scheduler are not signaled.</summary>
    public static void SetScheduler(Document document, Action<Action> queueMicrotask)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(queueMicrotask);
        States.AddOrUpdate(document, new SignalSlots(queueMicrotask));
    }

    // DOM §4.2.3 insert and §4.2.4 remove: the steps that assign slottables.
    internal static void ChildrenChanged(Node parent, IReadOnlyList<Node>? added, IReadOnlyList<Node>? removed)
    {
        if ((parent.OwnerDocument ?? parent as Document) is not { } document || !States.TryGetValue(document, out var state))
        {
            return;
        }

        if (parent is Element { ShadowRoot: { } hostRoot })
        {
            Reassign(state, hostRoot);
        }

        if ((ContainsSlot(added) || ContainsSlot(removed)) && parent.GetRootNode(default) is ShadowRoot root)
        {
            Reassign(state, root);
        }

        if (parent is Element slot && FlatTree.IsSlotElement(slot) && slot.GetRootNode(default) is ShadowRoot slotRoot
            && slotRoot.AssignedNodes(slot).Count == 0)
        {
            Signal(state, slot);
        }
    }

    // DOM §4.2.2.1: changing a slottable's slot attribute or a slot's name
    // assigns slottables again.
    internal static void AttributeChanged(Element element, string? attributeNamespace, string localName)
    {
        if (attributeNamespace is not null
            || element.OwnerDocument is not { } document
            || !States.TryGetValue(document, out var state))
        {
            return;
        }

        if (localName == "slot" && element.ParentNode is Element { ShadowRoot: { } hostRoot })
        {
            Reassign(state, hostRoot);
        }
        else if (localName == "name" && FlatTree.IsSlotElement(element) && element.GetRootNode(default) is ShadowRoot root)
        {
            Reassign(state, root);
        }
    }

    // HTML assign(): the manual assignment changed.
    internal static void ManualAssignmentChanged(ShadowRoot root)
    {
        if (root.OwnerDocument is { } document && States.TryGetValue(document, out var state))
        {
            Reassign(state, root);
        }
    }

    private static bool ContainsSlot(IReadOnlyList<Node>? nodes)
    {
        if (nodes is null)
        {
            return false;
        }

        foreach (var node in nodes)
        {
            if (node is Element element && FlatTree.IsSlotElement(element))
            {
                return true;
            }

            foreach (var descendant in node.Descendants())
            {
                if (descendant is Element inner && FlatTree.IsSlotElement(inner))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Compares each slot's assigned nodes with what script last could have
    // seen and signals every slot whose list changed, in tree order. A slot
    // that left the tree loses its assigned nodes.
    private static void Reassign(SignalSlots state, ShadowRoot root)
    {
        var previous = Signaled.GetValue(root, static _ => new Dictionary<Element, Node[]>(ReferenceEqualityComparer.Instance));
        var current = new Dictionary<Element, Node[]>(ReferenceEqualityComparer.Instance);
        root.ForgetSlotAssignments();
        foreach (var node in root.Descendants())
        {
            if (node is not Element slot || !FlatTree.IsSlotElement(slot))
            {
                continue;
            }

            var assigned = root.AssignedNodes(slot);
            if (assigned.Count != 0)
            {
                current[slot] = [.. assigned];
            }

            if (!SameNodes(previous.GetValueOrDefault(slot), assigned))
            {
                Signal(state, slot);
            }
        }

        foreach (var (slot, _) in previous)
        {
            if (!current.ContainsKey(slot) && !ReferenceEquals(slot.GetRootNode(default), root))
            {
                Signal(state, slot);
            }
        }

        Signaled.AddOrUpdate(root, current);
    }

    private static bool SameNodes(Node[]? previous, IReadOnlyList<Node> current)
    {
        var count = previous?.Length ?? 0;
        if (count != current.Count)
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            if (!ReferenceEquals(previous![i], current[i]))
            {
                return false;
            }
        }

        return true;
    }

    // DOM §4.2.2.5 "signal a slot change": append the slot to the signal
    // slots once, then queue the mutation observer microtask.
    private static void Signal(SignalSlots state, Element slot)
    {
        if (!state.Pending.Add(slot))
        {
            return;
        }

        state.Order.Add(slot);
        if (state.Order.Count == 1)
        {
            state.QueueMicrotask(() => Fire(state));
        }
    }

    // DOM §4.3 "notify mutation observers", steps 3 to 6 for the signal slots.
    private static void Fire(SignalSlots state)
    {
        var slots = state.Order.ToArray();
        state.Order.Clear();
        state.Pending.Clear();
        foreach (var slot in slots)
        {
            slot.DispatchEvent(new Event("slotchange", new EventInit(Bubbles: true)) { IsTrusted = true });
        }
    }

    private sealed class SignalSlots(Action<Action> queueMicrotask)
    {
        public Action<Action> QueueMicrotask { get; } = queueMicrotask;

        public HashSet<Element> Pending { get; } = new(ReferenceEqualityComparer.Instance);

        public List<Element> Order { get; } = [];
    }
}
