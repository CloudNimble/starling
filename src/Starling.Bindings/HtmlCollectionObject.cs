using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal sealed class HtmlCollectionObject(JsRealm realm, JsObject? prototype, Func<IReadOnlyList<Element>> source) : IndexedNodeCollection<Element>(realm, prototype, source)
{
    public JsValue NamedItemValue(string name)
        => NamedItem(name) is { } e ? Wrap(e) : JsValue.Null;

    protected override Element? NamedItem(string name)
    {
        if (name.Length == 0)
        {
            return null;
        }

        var items = Items;
        foreach (var e in items)
        {
            if (e.GetAttribute("id") == name)
            {
                return e;
            }
        }

        foreach (var e in items)
        {
            if (e.Namespace == Element.HtmlNamespace && e.GetAttribute("name") == name)
            {
                return e;
            }
        }

        return null;
    }

    // The supported property names: each element's id, then the name attribute
    // of HTML-namespace elements, in tree order with no duplicates.
    protected override IEnumerable<string> SupportedNames()
    {
        // HTML §2.7.2.1 "supported property names": process each element in tree
        // order, appending its id then (for HTML elements) its name — so the two
        // keys of one element stay adjacent — skipping duplicates.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var e in Items)
        {
            var id = e.GetAttribute("id");
            if (!string.IsNullOrEmpty(id) && seen.Add(id))
            {
                names.Add(id);
            }

            if (e.Namespace == Element.HtmlNamespace)
            {
                var n = e.GetAttribute("name");
                if (!string.IsNullOrEmpty(n) && seen.Add(n))
                {
                    names.Add(n);
                }
            }
        }
        return names;
    }

}
