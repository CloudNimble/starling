// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Dom;

/// <summary>The <c>HTMLSlotElement</c> operations of HTML §4.12.4.</summary>
public static class SlotMembers
{
    private static readonly ConditionalWeakTable<Element, Node[]> ManuallyAssignedNodes = new();
    private static readonly ConditionalWeakTable<Node, Element> ManualSlotAssignments = new();

    extension(Element element)
    {
        /// <summary>HTML <c>assignedNodes()</c>. With <paramref name="options"/>
        /// flattening, nested slots are replaced by what they hold.</summary>
        public IReadOnlyList<Node> AssignedNodes(AssignedNodesOptions options) =>
            options.Flatten ? FlattenedSlottables(element) : SlotAssignedNodes(element);

        /// <summary>HTML <c>assignedElements()</c>: the element entries of <c>assignedNodes()</c>.</summary>
        public IReadOnlyList<Element> AssignedElements(AssignedNodesOptions options)
        {
            var nodes = options.Flatten ? FlattenedSlottables(element) : SlotAssignedNodes(element);
            var elements = new List<Element>(nodes.Count);
            foreach (var candidate in nodes)
            {
                if (candidate is Element assigned)
                {
                    elements.Add(assigned);
                }
            }

            return elements;
        }

        /// <summary>HTML <c>assign()</c>: replaces the slot's manually assigned
        /// nodes. A node leaves the slot it was manually assigned to before.
        /// Only a shadow root in manual slot assignment mode reads the list.</summary>
        public void Assign(IReadOnlyList<Node> nodes)
        {
            if (ManuallyAssignedNodes.TryGetValue(element, out var previous))
            {
                foreach (var slottable in previous)
                {
                    ManualSlotAssignments.Remove(slottable);
                }
            }

            var set = new List<Node>(nodes.Count);
            var seen = new HashSet<Node>(ReferenceEqualityComparer.Instance);
            var roots = new List<ShadowRoot>();
            var rootSet = new HashSet<ShadowRoot>(ReferenceEqualityComparer.Instance);
            foreach (var slottable in nodes)
            {
                if (ManualSlotAssignments.TryGetValue(slottable, out var oldSlot)
                    && !ReferenceEquals(oldSlot, element)
                    && ManuallyAssignedNodes.TryGetValue(oldSlot, out var oldList))
                {
                    ManuallyAssignedNodes.AddOrUpdate(oldSlot, Array.FindAll(oldList, n => !ReferenceEquals(n, slottable)));
                    if (oldSlot.GetRootNode(default) is ShadowRoot oldRoot && rootSet.Add(oldRoot))
                    {
                        roots.Add(oldRoot);
                    }
                }

                ManualSlotAssignments.AddOrUpdate(slottable, element);
                if (seen.Add(slottable))
                {
                    set.Add(slottable);
                }
            }

            ManuallyAssignedNodes.AddOrUpdate(element, [.. set]);
            if (element.GetRootNode(default) is ShadowRoot root && rootSet.Add(root))
            {
                roots.Insert(0, root);
            }

            foreach (var affected in roots)
            {
                affected.InvalidateSlotAssignments();
                SlotChangeSignals.ManualAssignmentChanged(affected);
            }
        }
    }

    /// <summary>The nodes manually assigned to <paramref name="slot"/>, in assignment order.</summary>
    internal static IReadOnlyList<Node> ManualAssignments(Element slot) =>
        ManuallyAssignedNodes.TryGetValue(slot, out var nodes) ? nodes : [];

    private static IReadOnlyList<Node> SlotAssignedNodes(Element slot) =>
        FlatTree.IsSlotElement(slot) && slot.GetRootNode(default) is ShadowRoot root ? root.AssignedNodes(slot) : [];

    // DOM §4.2.2.3 "find flattened slottables", with an explicit stack: slots
    // nest as deep as the tree does.
    private static List<Node> FlattenedSlottables(Element slot)
    {
        var result = new List<Node>();
        if (slot.GetRootNode(default) is not ShadowRoot)
        {
            return result;
        }

        var stack = new Stack<(IReadOnlyList<Node> Nodes, int Next)>();
        stack.Push((SlottablesOrFallback(slot), 0));
        while (stack.Count > 0)
        {
            var (nodes, next) = stack.Pop();
            if (next >= nodes.Count)
            {
                continue;
            }

            stack.Push((nodes, next + 1));
            var current = nodes[next];
            if (current is Element nested && FlatTree.IsSlotElement(nested) && nested.GetRootNode(default) is ShadowRoot)
            {
                stack.Push((SlottablesOrFallback(nested), 0));
            }
            else
            {
                result.Add(current);
            }
        }

        return result;
    }

    private static IReadOnlyList<Node> SlottablesOrFallback(Element slot)
    {
        var assigned = SlotAssignedNodes(slot);
        if (assigned.Count > 0)
        {
            return assigned;
        }

        var children = new List<Node>();
        for (var child = slot.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is Element or Text)
            {
                children.Add(child);
            }
        }

        return children;
    }
}

/// <summary>HTML <c>AssignedNodesOptions</c>.</summary>
public readonly record struct AssignedNodesOptions(bool Flatten);
