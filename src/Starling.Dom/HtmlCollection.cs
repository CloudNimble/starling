// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

public sealed class HtmlCollection(Func<IReadOnlyList<Element>> source)
{
    public IReadOnlyList<Element> Items => source();
    public int Length => Items.Count;

    public Element? Item(int index)
    {
        var items = Items;
        return (uint)index < (uint)items.Count ? items[index] : null;
    }

    public Element? NamedItem(string name)
    {
        if (name.Length != 0)
        {
            foreach (var element in Items)
            {
                if (element.Id == name || (element.Namespace == Element.HtmlNamespace && element.GetAttribute("name") == name))
                {
                    return element;
                }
            }
        }

        return null;
    }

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

                if (element.Namespace == Element.HtmlNamespace && element.GetAttribute("name") is { Length: > 0 } name && seen.Add(name))
                {
                    yield return name;
                }
            }
        }
    }
}
