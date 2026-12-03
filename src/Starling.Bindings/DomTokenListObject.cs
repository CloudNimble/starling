using System.Globalization;
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// Exotic JS object backing a <c>DOMTokenList</c> (e.g. <c>element.classList</c>).
/// Adds integer-indexed access (<c>classList[0]</c>) over the token set while
/// the generated prototype supplies the interface members. The
/// VM resolves index reads through <see cref="GetOwnPropertyDescriptor"/>.
/// </summary>
internal sealed class DomTokenListObject : IdlInterfaces.PlatformObject
{
    private readonly DomTokenList _list;

    public DomTokenListObject(JsRealm realm, JsObject proto, DomTokenList list) : base(realm, proto, list)
    {
        _list = list;
    }


    public override JsValue Get(string name)
    {
        if (JsArray.IsArrayIndex(name, out var i))
        {
            return i < (uint)_list.Count ? JsValue.String(_list[(int)i]) : JsValue.Undefined;
        }

        return base.Get(name);
    }

    public override bool HasOwn(string name)
    {
        if (JsArray.IsArrayIndex(name, out var i))
        {
            return i < (uint)_list.Count;
        }

        return base.HasOwn(name);
    }

    public override PropertyDescriptor? GetOwnPropertyDescriptor(string name)
    {
        if (JsArray.IsArrayIndex(name, out var i))
        {
            return i < (uint)_list.Count
                ? PropertyDescriptor.Data(JsValue.String(_list[(int)i]), writable: false, enumerable: true, configurable: true)
                : null;
        }

        return base.GetOwnPropertyDescriptor(name);
    }

    public override IEnumerable<JsPropertyKey> OwnPropertyKeys
    {
        get
        {
            for (var i = 0; i < _list.Count; i++)
            {
                yield return JsPropertyKey.String(i.ToString(CultureInfo.InvariantCulture));
            }

            foreach (var k in base.OwnPropertyKeys)
            {
                yield return k;
            }
        }
    }
}
