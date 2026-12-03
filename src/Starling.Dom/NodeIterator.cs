// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Dom;

public sealed class NodeIterator : Traversal
{
    public Node ReferenceNode
    {
        get; private set;
    }
    public bool PointerBeforeReferenceNode
    {
        get; private set;
    }

    public NodeIterator(Node root, uint whatToShow, Func<Node, FilterResult>? filter) : base(root, whatToShow, filter)
    {
        if ((root.OwnerDocument ?? root as Document) is { } document)
        {
            RegisterIterator(document, this);
        }
        ReferenceNode = root;
        PointerBeforeReferenceNode = true;
    }

    private Node? Traverse(bool next)
    {
        var node = ReferenceNode;
        var beforeNode = PointerBeforeReferenceNode;

        while (true)
        {
            if (next)
            {
                if (!beforeNode)
                {
                    node = NextNodeInTree(node);
                    if (node is null || !Root.Contains(node))
                    {
                        return null;
                    }
                }
                else
                {
                    beforeNode = false;
                }
            }
            else
            {
                if (beforeNode)
                {
                    node = PreviousNodeInTree(node);
                    if (node is null || !Root.Contains(node))
                    {
                        return null;
                    }
                }
                else
                {
                    beforeNode = true;
                }
            }

            var result = ApplyFilter(node);
            if (result == FilterResult.Accept)
            {
                ReferenceNode = node;
                PointerBeforeReferenceNode = beforeNode;
                return node;
            }
        }
    }

    public Node? NextNode() => Traverse(true);
    public Node? PreviousNode() => Traverse(false);



    private void NodeRemoved(Node nodeBeingRemoved)
    {
        // §6.3.3: "If the node is root or is not an inclusive ancestor of
        // referenceNode, terminate these steps."
        if (ReferenceEquals(nodeBeingRemoved, Root))
        {
            return;
        }

        if (!nodeBeingRemoved.Contains(ReferenceNode))
        {
            return;
        }

        if (PointerBeforeReferenceNode)
        {
            // "If there is a node following the last inclusive descendant of
            // the node that is being removed …"
            var next = NextNodeDescendants(nodeBeingRemoved);
            if (next is not null && Root.Contains(next))
            {
                ReferenceNode = next;
                return;
            }
            // "Set the referenceNode attribute to the first node preceding the
            // node that is being removed and set the pointerBeforeReferenceNode
            // attribute to false."
            var prev = PreviousNodeInTree(nodeBeingRemoved);
            if (prev is not null)
            {
                ReferenceNode = prev;
                PointerBeforeReferenceNode = false;
            }
        }
        else
        {
            // "If the pointerBeforeReferenceNode attribute value is false, set
            // the referenceNode attribute to the first node preceding the node
            // that is being removed, and terminate these steps."
            var prev = PreviousNodeInTree(nodeBeingRemoved);
            if (prev is not null)
            {
                ReferenceNode = prev;
            }
        }
    }

    /// <summary>First node following the last inclusive descendant of
    /// <paramref name="node"/> (i.e. the node after the subtree rooted
    /// at <paramref name="node"/>).</summary>
    private static Node? NextNodeDescendants(Node node)
    {
        for (var n = node; n is not null; n = n.ParentNode)
        {
            if (n.NextSibling is not null)
            {
                return n.NextSibling;
            }
        }
        return null;
    }

    private static readonly ConditionalWeakTable<Document, List<WeakReference<NodeIterator>>>
        LiveIterators = new();

    private static void RegisterIterator(Document doc, NodeIterator iter)
    {
        var list = LiveIterators.GetValue(doc, _ => new List<WeakReference<NodeIterator>>());
        lock (list)
        {
            list.Add(new WeakReference<NodeIterator>(iter));
        }
    }

    /// <summary>DOM §6.3.3 — NodeIterator pre-removal steps. Called from
    /// <see cref="Node.RemoveChild"/> (and remove-from-parent) when a node is
    /// removed from a document so each live iterator can update its
    /// referenceNode / pointerBeforeReferenceNode.</summary>
    internal static void NotifyNodeRemoval(Document doc, Node nodeBeingRemoved)
    {
        if (!LiveIterators.TryGetValue(doc, out var list))
        {
            return;
        }

        lock (list)
        {
            list.RemoveAll(wr => !wr.TryGetTarget(out _)); // prune dead refs
            foreach (var wr in list)
            {
                if (wr.TryGetTarget(out var iter))
                {
                    iter.NodeRemoved(nodeBeingRemoved);
                }
            }
        }
    }
    private static Node? NextNodeInTree(Node node)
    {
        if (node.FirstChild is not null)
        {
            return node.FirstChild;
        }

        for (var n = node; n is not null; n = n.ParentNode)
        {
            if (n.NextSibling is not null)
            {
                return n.NextSibling;
            }
        }
        return null;
    }

    /// <summary>First node preceding <paramref name="node"/> in tree order.
    /// null when none.</summary>
    private static Node? PreviousNodeInTree(Node node)
    {
        if (node.PreviousSibling is not null)
        {
            var n = node.PreviousSibling;
            while (n.LastChild is not null)
            {
                n = n.LastChild;
            }

            return n;
        }
        return node.ParentNode;
    }

    public void Detach()
    {
    }
}
