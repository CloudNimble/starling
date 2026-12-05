// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>
/// HTML §2.6.2.1 <c>HTMLAllCollection</c>: every element of a document, in
/// tree order.
/// </summary>
public sealed class HtmlAllCollection(Document document)
{
    // HTML §2.6.2.1: the elements that "all"-named lookups match by name.
    private static readonly HashSet<string> NameableLocalNames = new(StringComparer.Ordinal)
    {
        "a", "button", "embed", "form", "frame", "frameset", "iframe", "img",
        "input", "map", "meta", "object", "select", "textarea",
    };

    public IReadOnlyList<Element> Items => [.. document.DescendantElements()];

    public int Length => Items.Count;

    /// <summary>The element at <paramref name="index"/>, or null when out of range.</summary>
    public Element? Item(int index)
    {
        var items = Items;
        return (uint)index < (uint)items.Count ? items[index] : null;
    }

    /// <summary>HTML §2.6.2.1 "get the all-named elements": the elements whose
    /// ID is <paramref name="name"/>, and the nameable elements whose name
    /// attribute is. Empty for an empty name.</summary>
    public IReadOnlyList<Element> AllNamed(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0)
        {
            return [];
        }

        return [.. Items.Where(element => element.Id == name || (IsNameable(element) && element.GetAttribute("name") == name))];
    }

    /// <summary>The supported property names: each non-empty ID, and each
    /// non-empty name attribute of a nameable element, in tree order, once.</summary>
    public IEnumerable<string> SupportedNames
    {
        get
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in Items)
            {
                if (element.Id is { Length: > 0 } id && seen.Add(id))
                {
                    yield return id;
                }

                if (IsNameable(element) && element.GetAttribute("name") is { Length: > 0 } name && seen.Add(name))
                {
                    yield return name;
                }
            }
        }
    }

    private static bool IsNameable(Element element) =>
        element.Namespace == Element.HtmlNamespace && NameableLocalNames.Contains(element.LocalName);
}
