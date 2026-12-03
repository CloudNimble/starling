// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal abstract class IndexedNodeCollection<T>(JsRealm realm, JsObject? prototype, Func<IReadOnlyList<T>> source) : JsObject(prototype) where T : Node
{
    protected IReadOnlyList<T> Items => source();
    protected JsValue Wrap(Node node) => JsValue.Object(DomWrappers.Wrap(realm, node));
    protected virtual Node? NamedItem(string name) => null;
    protected virtual IEnumerable<string> SupportedNames() => [];
    public int Count => Items.Count;

    public JsValue Item(int index)
    {
        var items = Items;
        return (uint)index < (uint)items.Count ? Wrap(items[index]) : JsValue.Null;
    }

    public IEnumerable<JsValue> Values()
    {
        foreach (var node in Items)
        {
            yield return Wrap(node);
        }
    }

    // Neither interface overrides built-ins. A named item cannot hide an expando or prototype member.
    private bool Shadowed(string name)
    {
        if (base.HasOwn(name))
        {
            return true;
        }
        for (var p = GetPrototypeOf(); p is not null; p = p.GetPrototypeOf())
        {
            if (p.HasOwn(name))
            {
                return true;
            }
        }
        return false;
    }

    private Node? VisibleItem(string name)
    {
        if (JsArray.IsArrayIndex(name, out var index))
        {
            var items = Items;
            return index < items.Count ? items[(int)index] : null;
        }
        return NamedItem(name) is { } named && !Shadowed(name) ? named : null;
    }

    public override JsValue Get(string name) => VisibleItem(name) is { } node ? Wrap(node) : base.Get(name);

    public override bool HasOwn(string name) => VisibleItem(name) is not null || base.HasOwn(name);

    public override PropertyDescriptor? GetOwnPropertyDescriptor(string name) => VisibleItem(name) is { } node
        ? PropertyDescriptor.Data(Wrap(node), writable: false, enumerable: true, configurable: true)
        : base.GetOwnPropertyDescriptor(name);

    public override IEnumerable<string> Keys
    {
        get
        {
            int count = Count;
            for (int i = 0; i < count; i++)
            {
                yield return i.ToString(CultureInfo.InvariantCulture);
            }
            foreach (var name in SupportedNames())
            {
                if (!JsArray.IsArrayIndex(name, out _) && !Shadowed(name))
                {
                    yield return name;
                }
            }
            foreach (var key in base.Keys)
            {
                yield return key;
            }
        }
    }

    public override IEnumerable<JsPropertyKey> OwnPropertyKeys
    {
        get
        {
            foreach (var key in Keys)
            {
                yield return JsPropertyKey.String(key);
            }
            foreach (var key in SymbolKeys)
            {
                yield return JsPropertyKey.Symbol(key);
            }
        }
    }

    // Indexed writes fail even past the end; non-index names can become expandos.
    private bool ReadOnly(string name) => JsArray.IsArrayIndex(name, out _) || (NamedItem(name) is not null && !Shadowed(name));

    public override void Set(string name, JsValue value)
    {
        if (!ReadOnly(name))
        {
            base.Set(name, value);
        }
    }

    public override bool Delete(string name) => !ReadOnly(name) && base.Delete(name);
    public override bool DefineOwnProperty(string name, PropertyDescriptor desc) => !ReadOnly(name) && base.DefineOwnProperty(name, desc);
}
