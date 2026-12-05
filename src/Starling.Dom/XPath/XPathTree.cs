// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using System.Text;

namespace Starling.Dom.XPath;

/// <summary>The XPath 1.0 data model (§5) over Starling DOM nodes. An element is the parent of its
/// attributes, attributes come after their element and before its children in document order, and
/// document type nodes and namespace declarations are not part of the tree.</summary>
internal static class XPathTree
{
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    public static Node? Parent(Node node) => node is AttrNode attr ? attr.OwnerElement : node.ParentNode;

    public static Node Root(Node node)
    {
        var current = node;
        while (Parent(current) is { } parent)
        {
            current = parent;
        }

        return current;
    }

    public static bool IsAttribute(AttrNode attr) => attr.Namespace != XmlnsNamespace;

    public static IEnumerable<Node> Children(Node node)
    {
        if (node is AttrNode)
        {
            yield break;
        }

        for (var child = node.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is not DocumentType)
            {
                yield return child;
            }
        }
    }

    public static IEnumerable<Node> Attributes(Node node)
    {
        if (node is not Element element)
        {
            yield break;
        }

        foreach (var attr in element.Attributes)
        {
            if (IsAttribute(attr))
            {
                yield return attr;
            }
        }
    }

    /// <summary>Descendants of <paramref name="node"/> in document order, without attributes.</summary>
    public static IEnumerable<Node> Descendants(Node node)
    {
        if (node is AttrNode)
        {
            yield break;
        }

        var current = node.FirstChild;
        while (current is not null)
        {
            if (current is not DocumentType)
            {
                yield return current;
            }

            if (current.FirstChild is { } first)
            {
                current = first;
                continue;
            }

            while (current is not null && current.NextSibling is null)
            {
                current = current.ParentNode;
                if (ReferenceEquals(current, node))
                {
                    yield break;
                }
            }

            current = current?.NextSibling;
        }
    }

    /// <summary>The subtree of <paramref name="node"/> in reverse document order: the last
    /// descendant first and <paramref name="node"/> itself last. The walk is iterative, so tree
    /// depth does not use stack.</summary>
    private static IEnumerable<Node> ReverseSubtree(Node node)
    {
        var current = LastDescendantOrSelf(node);
        while (true)
        {
            if (current is not DocumentType)
            {
                yield return current;
            }

            if (ReferenceEquals(current, node))
            {
                yield break;
            }

            current = current.PreviousSibling is { } previous ? LastDescendantOrSelf(previous) : current.ParentNode!;
        }
    }

    private static Node LastDescendantOrSelf(Node node)
    {
        var current = node;
        while (current.LastChild is { } last)
        {
            current = last;
        }

        return current;
    }

    public static IEnumerable<Node> Axis(XPathAxis axis, Node node)
    {
        switch (axis)
        {
            case XPathAxis.Child:
                return Children(node);
            case XPathAxis.Descendant:
                return Descendants(node);
            case XPathAxis.DescendantOrSelf:
                return Prepend(node, Descendants(node));
            case XPathAxis.Parent:
                return Parent(node) is { } parent ? [parent] : [];
            case XPathAxis.Ancestor:
                return Ancestors(node);
            case XPathAxis.AncestorOrSelf:
                return Prepend(node, Ancestors(node));
            case XPathAxis.FollowingSibling:
                return FollowingSiblings(node);
            case XPathAxis.PrecedingSibling:
                return PrecedingSiblings(node);
            case XPathAxis.Following:
                return Following(node);
            case XPathAxis.Preceding:
                return Preceding(node);
            case XPathAxis.Attribute:
                return Attributes(node);
            case XPathAxis.Self:
                return [node];
            case XPathAxis.Namespace:
                // Starling DOM has no namespace nodes, and XPathResult can only return DOM nodes.
                return [];
            default:
                throw new ArgumentOutOfRangeException(nameof(axis));
        }
    }

    public static bool IsReverse(XPathAxis axis) =>
        axis is XPathAxis.Ancestor or XPathAxis.AncestorOrSelf or XPathAxis.Preceding or XPathAxis.PrecedingSibling;

    private static IEnumerable<Node> Prepend(Node first, IEnumerable<Node> rest)
    {
        yield return first;
        foreach (var node in rest)
        {
            yield return node;
        }
    }

    private static IEnumerable<Node> Ancestors(Node node)
    {
        for (var parent = Parent(node); parent is not null; parent = Parent(parent))
        {
            yield return parent;
        }
    }

    private static IEnumerable<Node> FollowingSiblings(Node node)
    {
        if (node is AttrNode)
        {
            yield break;
        }

        for (var sibling = node.NextSibling; sibling is not null; sibling = sibling.NextSibling)
        {
            if (sibling is not DocumentType)
            {
                yield return sibling;
            }
        }
    }

    private static IEnumerable<Node> PrecedingSiblings(Node node)
    {
        if (node is AttrNode)
        {
            yield break;
        }

        for (var sibling = node.PreviousSibling; sibling is not null; sibling = sibling.PreviousSibling)
        {
            if (sibling is not DocumentType)
            {
                yield return sibling;
            }
        }
    }

    // §2.2: nodes after the context node in document order, minus its descendants, attributes and
    // namespace nodes. An attribute's following nodes start with its element's descendants.
    private static IEnumerable<Node> Following(Node node)
    {
        var start = node;
        if (node is AttrNode attr)
        {
            if (attr.OwnerElement is not { } owner)
            {
                yield break;
            }

            foreach (var descendant in Descendants(owner))
            {
                yield return descendant;
            }

            start = owner;
        }

        for (var current = start; current is not null; current = current.ParentNode)
        {
            for (var sibling = current.NextSibling; sibling is not null; sibling = sibling.NextSibling)
            {
                if (sibling is not DocumentType)
                {
                    yield return sibling;
                }

                foreach (var descendant in Descendants(sibling))
                {
                    yield return descendant;
                }
            }
        }
    }

    // §2.2: nodes before the context node in document order, minus its ancestors, attributes and
    // namespace nodes, in reverse document order.
    private static IEnumerable<Node> Preceding(Node node)
    {
        var start = node is AttrNode attr ? attr.OwnerElement : node;
        for (var current = start; current is not null; current = current.ParentNode)
        {
            for (var sibling = current.PreviousSibling; sibling is not null; sibling = sibling.PreviousSibling)
            {
                foreach (var preceding in ReverseSubtree(sibling))
                {
                    yield return preceding;
                }
            }
        }
    }

    /// <summary>§5 string-value of a node.</summary>
    public static string StringValue(Node node)
    {
        switch (node)
        {
            case AttrNode attr:
                return attr.Value;
            case CharacterData data:
                return data.Data;
            case Element or Document or DocumentFragment:
                {
                    StringBuilder? builder = null;
                    string? single = null;
                    foreach (var descendant in Descendants(node))
                    {
                        if (descendant is not Text text)
                        {
                            continue;
                        }

                        if (single is null && builder is null)
                        {
                            single = text.Data;
                        }
                        else
                        {
                            builder ??= new StringBuilder(single);
                            builder.Append(text.Data);
                        }
                    }

                    return builder?.ToString() ?? single ?? "";
                }
            default:
                return "";
        }
    }

    /// <summary>Sorts <paramref name="nodes"/> into document order and removes duplicates.</summary>
    public static IReadOnlyList<Node> SortUnique(List<Node> nodes)
    {
        if (nodes.Count < 2)
        {
            return nodes;
        }

        var unique = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        var distinct = new List<Node>(nodes.Count);
        foreach (var node in nodes)
        {
            if (unique.Add(node))
            {
                distinct.Add(node);
            }
        }

        if (distinct.Count < 2)
        {
            return distinct;
        }

        if (distinct.Count <= 32)
        {
            distinct.Sort(ComparePositions);
            return distinct;
        }

        return SortByWalk(distinct, unique);
    }

    // Larger sets: number the members by one walk of each tree they belong to.
    private static List<Node> SortByWalk(List<Node> nodes, HashSet<Node> members)
    {
        var order = new Dictionary<Node, int>(ReferenceEqualityComparer.Instance);
        var roots = new List<Node>();
        var seenRoots = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        var rootOf = new Dictionary<Node, Node>(ReferenceEqualityComparer.Instance);
        foreach (var node in nodes)
        {
            var root = MemoizedRoot(node, rootOf);
            if (seenRoots.Add(root))
            {
                roots.Add(root);
            }
        }

        roots.Sort(CompareRoots);
        int index = 0;
        foreach (var root in roots)
        {
            Number(root, members, order, ref index);
            foreach (var descendant in Descendants(root))
            {
                Number(descendant, members, order, ref index);
                if (order.Count == members.Count)
                {
                    break;
                }
            }
        }

        nodes.Sort((a, b) => order[a].CompareTo(order[b]));
        return nodes;
    }

    // Members often share long ancestor chains, so each ancestor's root is looked up once.
    private static Node MemoizedRoot(Node node, Dictionary<Node, Node> rootOf)
    {
        var path = new List<Node>();
        Node current = node;
        Node root;
        while (true)
        {
            if (rootOf.TryGetValue(current, out var known))
            {
                root = known;
                break;
            }

            path.Add(current);
            if (Parent(current) is not { } parent)
            {
                root = current;
                break;
            }

            current = parent;
        }

        foreach (var visited in path)
        {
            rootOf[visited] = root;
        }

        return root;
    }

    private static void Number(Node node, HashSet<Node> members, Dictionary<Node, int> order, ref int index)
    {
        if (members.Contains(node))
        {
            order[node] = index;
        }

        index++;
        foreach (var attr in Attributes(node))
        {
            if (members.Contains(attr))
            {
                order[attr] = index;
            }

            index++;
        }
    }

    public static int ComparePositions(Node a, Node b)
    {
        if (ReferenceEquals(a, b))
        {
            return 0;
        }

        var pathA = PathFromRoot(a);
        var pathB = PathFromRoot(b);
        if (!ReferenceEquals(pathA[0], pathB[0]))
        {
            return CompareRoots(pathA[0], pathB[0]);
        }

        int i = 1;
        while (i < pathA.Count && i < pathB.Count && ReferenceEquals(pathA[i], pathB[i]))
        {
            i++;
        }

        if (i == pathA.Count)
        {
            return -1;
        }

        if (i == pathB.Count)
        {
            return 1;
        }

        return CompareSiblings(pathA[i - 1], pathA[i], pathB[i]);
    }

    private static List<Node> PathFromRoot(Node node)
    {
        var path = new List<Node>();
        for (Node? current = node; current is not null; current = Parent(current))
        {
            path.Add(current);
        }

        path.Reverse();
        return path;
    }

    private static int CompareSiblings(Node parent, Node x, Node y)
    {
        if (x is AttrNode && y is not AttrNode)
        {
            return -1;
        }

        if (y is AttrNode && x is not AttrNode)
        {
            return 1;
        }

        if (x is AttrNode && parent is Element element)
        {
            foreach (var attr in element.Attributes)
            {
                if (ReferenceEquals(attr, x))
                {
                    return -1;
                }

                if (ReferenceEquals(attr, y))
                {
                    return 1;
                }
            }

            return 0;
        }

        for (var sibling = x.NextSibling; sibling is not null; sibling = sibling.NextSibling)
        {
            if (ReferenceEquals(sibling, y))
            {
                return -1;
            }
        }

        return 1;
    }

    // Separate trees have an implementation-dependent but stable order (§5).
    private static int CompareRoots(Node a, Node b)
    {
        if (ReferenceEquals(a, b))
        {
            return 0;
        }

        int byHash = RuntimeHelpers.GetHashCode(a).CompareTo(RuntimeHelpers.GetHashCode(b));
        return byHash != 0 ? byHash : a.CompareDocumentPosition(b) == (1 | 32 | 4) ? -1 : 1;
    }
}

internal enum XPathAxis
{
    Unknown = 0,
    Ancestor,
    AncestorOrSelf,
    Attribute,
    Child,
    Descendant,
    DescendantOrSelf,
    Following,
    FollowingSibling,
    Namespace,
    Parent,
    Preceding,
    PrecedingSibling,
    Self,
}
