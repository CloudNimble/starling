// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

public class HtmlCollection
{
    private readonly Func<IReadOnlyList<Element>> _source;
    private readonly Node? _root;
    private Document? _document;
    private int _version;
    private IReadOnlyList<Element>? _items;
    private Dictionary<string, Element>? _named;

    /// <summary>A collection that runs <paramref name="source"/> on every read.</summary>
    public HtmlCollection(Func<IReadOnlyList<Element>> source) => _source = source;

    /// <summary>A collection whose members depend only on the tree and the attributes
    /// in the document of <paramref name="root"/>. Reads reuse one snapshot and one
    /// name index until that document's mutation version changes.</summary>
    public HtmlCollection(Node root, Func<IReadOnlyList<Element>> source)
    {
        _source = source;
        _root = root;
    }

    public IReadOnlyList<Element> Items
    {
        get
        {
            if (_root?.OwnerDocument is not { } document)
            {
                return _source();
            }

            if (_items is not null && ReferenceEquals(document, _document) && document.MutationVersion == _version)
            {
                return _items;
            }

            _items = _source();
            _named = null;
            _document = document;
            _version = document.MutationVersion;
            return _items;
        }
    }

    public int Length => Items.Count;

    public Element? Item(int index)
    {
        var items = Items;
        return (uint)index < (uint)items.Count ? items[index] : null;
    }

    public Element? NamedItem(string name)
    {
        if (name.Length == 0)
        {
            return null;
        }

        var items = Items;
        if (_root is not null)
        {
            return NameIndex(items).GetValueOrDefault(name);
        }

        foreach (var element in items)
        {
            if (element.Id == name || (element.Namespace == Element.HtmlNamespace && element.GetAttribute("name") == name))
            {
                return element;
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

    // DOM namedItem: the first element in tree order whose ID or HTML name matches.
    private Dictionary<string, Element> NameIndex(IReadOnlyList<Element> items)
    {
        if (_named is not null)
        {
            return _named;
        }

        var named = new Dictionary<string, Element>(StringComparer.Ordinal);
        foreach (var element in items)
        {
            if (element.Id is { Length: > 0 } id)
            {
                named.TryAdd(id, element);
            }

            if (element.Namespace == Element.HtmlNamespace && element.GetAttribute("name") is { Length: > 0 } name)
            {
                named.TryAdd(name, element);
            }
        }

        return _named = named;
    }
}
