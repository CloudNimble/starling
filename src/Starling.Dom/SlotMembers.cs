// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Dom;

/// <summary>The slot members of DOM §4.2.2 and HTML §4.12.4: <c>slot</c>,
/// <c>assignedSlot</c> and the <c>HTMLSlotElement</c> operations.</summary>
public static class SlotMembers
{
    private static readonly ConditionalWeakTable<Element, Node[]> ManuallyAssignedNodes = new();
    private static readonly ConditionalWeakTable<Node, Element> ManualSlotAssignments = new();
    private static readonly ConditionalWeakTable<Element, DomTokenList> PartLists = new();

    extension(Node node)
    {
        /// <summary>DOM §4.2.2.3 "find a slot" with the open flag set: the slot
        /// the node is assigned to, or null when there is none or its shadow root is closed.</summary>
        public Element? AssignedSlot =>
            node is Element or Text && node.ParentNode is Element { ShadowRoot: { Mode: ShadowRootMode.Open } shadow }
                ? shadow.AssignedSlot(node)
                : null;
    }

    extension(Element element)
    {
        /// <summary>The <c>slot</c> content attribute, or the empty string.</summary>
        public string Slot
        {
            get => element.GetAttribute("slot") ?? string.Empty;
            set => element.SetAttribute("slot", value);
        }

        /// <summary>The live token list of the <c>part</c> attribute. Each element has one.</summary>
        public DomTokenList Part => PartLists.GetValue(element, static e => e.TokenListFor("part"));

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
            foreach (var slottable in nodes)
            {
                if (ManualSlotAssignments.TryGetValue(slottable, out var oldSlot)
                    && ManuallyAssignedNodes.TryGetValue(oldSlot, out var oldList))
                {
                    ManuallyAssignedNodes.AddOrUpdate(oldSlot, Array.FindAll(oldList, n => !ReferenceEquals(n, slottable)));
                }

                ManualSlotAssignments.AddOrUpdate(slottable, element);
                if (!set.Contains(slottable))
                {
                    set.Add(slottable);
                }
            }

            ManuallyAssignedNodes.AddOrUpdate(element, [.. set]);
            if (element.GetRootNode(default) is ShadowRoot root)
            {
                root.InvalidateSlotAssignments();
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
