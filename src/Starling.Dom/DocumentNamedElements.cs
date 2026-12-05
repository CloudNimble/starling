// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>
/// Counts, per name, the elements of a document tree that a named-property
/// lookup on the document's Window or on the document can return: the ID of an
/// HTML element, and the <c>name</c> of an HTML <c>embed</c>, <c>form</c>,
/// <c>frame</c>, <c>iframe</c>, <c>img</c> or <c>object</c>. A name with no
/// count matches nothing, so a lookup of it never walks the tree. A count can
/// exceed the true number of matches; the lookup that walks the tree decides.
/// </summary>
internal sealed class DocumentNamedElements
{
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    public static DocumentNamedElements Build(Document document)
    {
        var index = new DocumentNamedElements();
        foreach (var node in document.Descendants())
        {
            if (node is Element element)
            {
                index.AddElement(element);
            }
        }

        return index;
    }

    public bool MayContain(string name) => _counts.ContainsKey(name);

    /// <summary>Counts <paramref name="root"/> and its descendants. Shadow trees
    /// are not part of the document tree, so they are skipped.</summary>
    public void AddSubtree(Node root)
    {
        if (root is Element element)
        {
            AddElement(element);
        }

        foreach (var node in root.Descendants())
        {
            if (node is Element descendant)
            {
                AddElement(descendant);
            }
        }
    }

    public void RemoveSubtree(Node root)
    {
        if (root is Element element)
        {
            RemoveElement(element);
        }

        foreach (var node in root.Descendants())
        {
            if (node is Element descendant)
            {
                RemoveElement(descendant);
            }
        }
    }

    public void AttributeChanged(Element element, string localName, string? oldValue, string? newValue)
    {
        if (!Counts(element, localName))
        {
            return;
        }

        Decrement(oldValue);
        Increment(newValue);
    }

    /// <summary>Whether the <paramref name="attributeLocalName"/> attribute of
    /// <paramref name="element"/> names it for a named-property lookup.</summary>
    public static bool Counts(Element element, string attributeLocalName) =>
        element.Namespace == Element.HtmlNamespace
        && (attributeLocalName == "id"
            || (attributeLocalName == "name" && element.LocalName is "embed" or "form" or "frame" or "iframe" or "img" or "object"));

    private void AddElement(Element element)
    {
        if (element.Namespace != Element.HtmlNamespace)
        {
            return;
        }

        Increment(element.GetAttribute("id"));
        if (Counts(element, "name"))
        {
            Increment(element.GetAttribute("name"));
        }
    }

    private void RemoveElement(Element element)
    {
        if (element.Namespace != Element.HtmlNamespace)
        {
            return;
        }

        Decrement(element.GetAttribute("id"));
        if (Counts(element, "name"))
        {
            Decrement(element.GetAttribute("name"));
        }
    }

    private void Increment(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        _counts[name] = _counts.GetValueOrDefault(name) + 1;
    }

    private void Decrement(string? name)
    {
        if (string.IsNullOrEmpty(name) || !_counts.TryGetValue(name, out var count))
        {
            return;
        }

        if (count <= 1)
        {
            _counts.Remove(name);
        }
        else
        {
            _counts[name] = count - 1;
        }
    }
}
