// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// Web IDL §3.7.4 named properties object of <c>Window</c>
/// (<c>WindowProperties</c>), between <c>Window.prototype</c> and
/// <c>EventTarget.prototype</c>. Its own properties are HTML §7.2.2.3 "named
/// access on the Window object": a child navigable's name, the ID of an HTML
/// element and the name of an <c>embed</c>, <c>form</c>, <c>img</c> or
/// <c>object</c> element in the document tree. Window lacks
/// [LegacyOverrideBuiltIns], so the global's own properties and every
/// prototype property hide a name.
/// </summary>
internal sealed class WindowNamedProperties : JsObject
{
    private readonly JsRealm _realm;

    // Each name a global read hits is looked up twice (HasProperty, then Get);
    // the last element result serves the second lookup while the tree is unchanged.
    private Document? _cachedDocument;
    private int _cachedVersion;
    private string? _cachedName;
    private JsValue _cachedValue;

    public WindowNamedProperties(JsRealm realm, JsObject eventTargetPrototype) : base(eventTargetPrototype)
    {
        _realm = realm;

        // Named properties appear and disappear with the document, outside
        // this object's storage.
        DisableInlineCache();
        base.DefineOwnProperty(SymbolCtor.ToStringTag,
            PropertyDescriptor.Data(JsValue.String("WindowProperties"), writable: false, enumerable: false, configurable: true));
    }

    /// <summary>The Window's associated document, whose tree supplies the names.
    /// Null until the window is bound to a document.</summary>
    public Document? Document { get; set; }

    public override PropertyDescriptor? GetOwnPropertyDescriptor(string name)
    {
        if (Document is { } document
            && document.MayHaveNamedElement(name)
            && IsVisible(name)
            && Lookup(document, name) is { IsNull: false } value)
        {
            return PropertyDescriptor.Data(value, writable: true, enumerable: false, configurable: true);
        }

        return base.GetOwnPropertyDescriptor(name);
    }

    public override JsValue Get(string name) =>
        GetOwnPropertyDescriptor(name) is { IsAccessor: false } own ? own.Value : base.Get(name);

    public override bool HasOwn(string name) => GetOwnPropertyDescriptor(name) is not null;

    // Web IDL §3.7.4.2-3: [[DefineOwnProperty]] and [[Delete]] return false.
    public override bool DefineOwnProperty(string name, PropertyDescriptor desc) => false;

    public override bool DefineOwnProperty(JsSymbol symbol, PropertyDescriptor desc) => false;

    protected override bool DefineOwnPropertyPartial(JsPropertyKey key, PropertyDescriptor desc, DescriptorFields present) => false;

    public override void Set(string name, JsValue value)
    {
    }

    public override void Set(JsSymbol symbol, JsValue value)
    {
    }

    public override bool Delete(string name) => false;

    public override bool Delete(JsSymbol symbol) => false;

    // Web IDL §3.7.4.4: an immutable prototype exotic object.
    public override bool SetPrototypeOf(JsObject? proto) => ReferenceEquals(proto, GetPrototypeOf());

    // Web IDL §3.7.4.5.
    public override bool PreventExtensions() => false;

    // Web IDL §3.10 "named property visibility algorithm" with the global object:
    // no own property of the global and no prototype property above it.
    private bool IsVisible(string name)
    {
        var global = _realm.GlobalObject;
        if (global.HasOwn(name))
        {
            return false;
        }

        for (var proto = global.GetPrototypeOf(); proto is not null; proto = proto.GetPrototypeOf())
        {
            if (proto is not WindowNamedProperties && proto.GetOwnPropertyDescriptor(name) is not null)
            {
                return false;
            }
        }

        return true;
    }

    // HTML §7.2.2.3 [[GetOwnProperty]] steps: a child navigable wins over every
    // element; otherwise one element, or an HTMLCollection of all of them.
    private JsValue Lookup(Document document, string name)
    {
        if (ReferenceEquals(_cachedDocument, document) && _cachedVersion == document.MutationVersion && _cachedName == name)
        {
            return _cachedValue;
        }

        Element? first = null;
        var several = false;
        foreach (var node in document.Descendants())
        {
            if (node is not Element element || element.Namespace != Element.HtmlNamespace)
            {
                continue;
            }

            if (IsChildNavigableNamed(element, name))
            {
                return FrameWindow(element);
            }

            if (IsNamedObject(element, name))
            {
                if (first is null)
                {
                    first = element;
                }
                else
                {
                    several = true;
                }
            }
        }

        var value = several
            ? NodeBindings.BuildHtmlCollection(_realm, () => NamedObjects(document, name))
            : IdlMarshal.Wrap(_realm, first);
        _cachedDocument = document;
        _cachedVersion = document.MutationVersion;
        _cachedName = name;
        _cachedValue = value;
        return value;
    }

    private static bool IsChildNavigableNamed(Element element, string name) =>
        element.LocalName is "iframe" or "frame"
        && element.GetAttribute("name") == name
        && IFrameBinding.IsFrameElement(element);

    private static bool IsNamedObject(Element element, string name) =>
        element.GetAttribute("id") == name
        || (element.LocalName is "embed" or "form" or "img" or "object" && element.GetAttribute("name") == name);

    private static List<Element> NamedObjects(Document document, string name)
    {
        var result = new List<Element>();
        foreach (var node in document.Descendants())
        {
            if (node is Element { Namespace: Element.HtmlNamespace } element && IsNamedObject(element, name))
            {
                result.Add(element);
            }
        }

        return result;
    }

    private JsValue FrameWindow(Element frame)
    {
        var context = IFrameBinding.EnsureContext(frame);
        IFrameBinding.EnsureContentWindow(_realm, context);
        return context.Runtime is { } runtime ? JsValue.Object(WindowProxies.For(_realm, runtime.Realm)) : JsValue.Null;
    }
}
