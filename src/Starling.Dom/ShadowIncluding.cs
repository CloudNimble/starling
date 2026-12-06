// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>DOM §4.2.2 shadow-including tree relations and retargeting.</summary>
internal static class ShadowIncluding
{
    /// <summary>The node's parent, or the host when <paramref name="node"/> is a shadow root.</summary>
    public static Node? Parent(Node node) => node.ParentNode ?? (node as ShadowRoot)?.Host;

    /// <summary>True when <paramref name="ancestor"/> is <paramref name="node"/> or a shadow-including ancestor
    /// of it.</summary>
    public static bool IsInclusiveAncestor(Node ancestor, Node node)
    {
        for (Node? current = node; current is not null; current = Parent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>DOM "retarget <paramref name="a"/> against <paramref name="b"/>": <paramref name="a"/> climbs
    /// to the host of each shadow tree that does not contain <paramref name="b"/>. A target that is not a node,
    /// such as a window, is returned unchanged.</summary>
    public static EventTarget? Retarget(EventTarget? a, EventTarget b)
    {
        while (a is Node node && node.GetRootNode(default) is ShadowRoot root
               && (b is not Node other || !IsInclusiveAncestor(root, other)))
        {
            a = root.Host;
        }

        return a;
    }

    /// <summary>DOM "find a slot" with the open flag unset: the slot <paramref name="node"/> is assigned to,
    /// including one in a closed shadow tree, or null.</summary>
    public static Element? AssignedSlot(Node node)
        => node is Element or Text && node.ParentNode is Element { ShadowRoot: { } shadow } ? shadow.AssignedSlot(node) : null;
}
