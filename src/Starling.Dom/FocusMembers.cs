// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>HTML §6.6.4 <c>DocumentOrShadowRoot.activeElement</c>.</summary>
public static class FocusMembers
{
    extension(ShadowRoot shadowRoot)
    {
        /// <summary>The focused element retargeted into this shadow root, or
        /// null when focus is outside it.</summary>
        public Element? ActiveElement => ActiveElementOf(shadowRoot);
    }

    /// <summary>The focused element of <paramref name="root"/>'s node document,
    /// retargeted against <paramref name="root"/>. Null when the result is not
    /// in <paramref name="root"/>'s tree. When the document itself has focus,
    /// a document answers with its body or document element.</summary>
    public static Element? ActiveElementOf(Node root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var document = root as Document ?? root.OwnerDocument;
        if (document is null)
        {
            return null;
        }

        Node candidate = Retarget(document.FocusedElement ?? (Node)document, root);
        if (!ReferenceEquals(candidate.GetRootNode(default), root))
        {
            return null;
        }

        if (candidate is Element element)
        {
            return element;
        }

        return document.HtmlBody ?? document.DocumentElement;
    }

    // DOM §4.2.2 "retarget A against B".
    private static Node Retarget(Node a, Node b)
    {
        while (a.GetRootNode(default) is ShadowRoot root && !IsShadowIncludingInclusiveAncestor(root, b))
        {
            a = root.Host;
        }

        return a;
    }

    private static bool IsShadowIncludingInclusiveAncestor(Node ancestor, Node node)
    {
        for (Node? current = node; current is not null; current = current.ParentNode ?? (current as ShadowRoot)?.Host)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
