using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Dom.Events;
using Starling.Js.Runtime;

namespace Starling.Bindings;

// AttrNode wrapping is handled through the Node cache since AttrNode extends Node.

/// <summary>
/// B5-1 — Lazy DOM-node ↔ JS-wrapper map. Each host node gets at most one JS
/// wrapper per realm, returned by every <see cref="Wrap"/> call. The wrapper's
/// prototype chain is wired so JS methods on Element/Document/Node/EventTarget
/// resolve via ordinary prototype walk.
/// </summary>
/// <remarks>
/// <para>Wrappers are stored in <see cref="ConditionalWeakTable{TKey, TValue}"/>
/// so they are released when the host node becomes unreachable. The cache is
/// keyed by the host node, not by the wrapper, so a single node observed
/// through two paths still resolves to the same JS object — preserving the
/// invariant <c>document.body === document.body</c>.</para>
/// </remarks>
public static class DomWrappers
{
    // Per-realm wrapper caches. Two realms (rare) get independent caches so a
    // wrapper from realm A isn't reused as the identity in realm B.
    private static readonly ConditionalWeakTable<JsRealm, ConditionalWeakTable<Node, JsObject>> NodeCachesPerRealm = new();

    /// <summary>Return the JS wrapper for <paramref name="target"/> on the
    /// supplied realm. Allocates a new wrapper the first time a node is
    /// observed; returns the cached wrapper on subsequent calls. The target of
    /// the Window maps to the global object. Other non-Node EventTargets fall
    /// back to a transient plain JS object.</summary>
    public static JsObject Wrap(JsRealm realm, EventTarget target)
    {
        ArgumentNullException.ThrowIfNull(realm);
        ArgumentNullException.ThrowIfNull(target);
        if (target is Node node)
        {
            return WrapNode(realm, node);
        }
        // The target of the Window is the global object.
        if (ReferenceEquals(EventTargetBinding.ResolveHost(JsValue.Object(realm.GlobalObject)), target))
        {
            return realm.GlobalObject;
        }

        if (EventTargetBinding.BoundWrapper(target) is { } bound)
        {
            return bound;
        }

        // Fallback: return a fresh wrapper bound to the host.
        var proto = realm.EventTargetPrototype ?? realm.ObjectPrototype;
        var fresh = new JsObject(proto);
        EventTargetBinding.BindWrapper(fresh, target);
        return fresh;
    }

    private static JsObject WrapNode(JsRealm realm, Node node)
    {
        var cache = NodeCachesPerRealm.GetValue(realm, _ => new ConditionalWeakTable<Node, JsObject>());
        if (cache.TryGetValue(node, out var existing))
        {
            return existing;
        }

        // CharacterData subtypes (Text, Comment, CData, PI) get their own
        // prototype so `instanceof Text` / `instanceof Comment` work.
        var proto = node switch
        {
            Document { IsHtml: false } => realm.XmlDocumentPrototype ?? realm.DocumentPrototype ?? realm.ObjectPrototype,
            Document => realm.DocumentPrototype ?? realm.ObjectPrototype,
            Element el => SelectElementPrototype(realm, el),
            AttrNode => realm.AttrPrototype ?? realm.NodePrototype ?? realm.ObjectPrototype,
            CData => NodeBindings.CDataSectionPrototypeFor(realm) ?? realm.TextPrototype ?? realm.NodePrototype ?? realm.ObjectPrototype,
            Text => realm.TextPrototype ?? realm.CharacterDataPrototype ?? realm.NodePrototype ?? realm.ObjectPrototype,
            Comment => realm.CommentPrototype ?? realm.CharacterDataPrototype ?? realm.NodePrototype ?? realm.ObjectPrototype,
            ProcessingInstruction => realm.ProcessingInstructionPrototype ?? realm.CharacterDataPrototype ?? realm.NodePrototype ?? realm.ObjectPrototype,
            ShadowRoot => realm.ShadowRootPrototype ?? realm.DocumentFragmentPrototype ?? realm.NodePrototype ?? realm.ObjectPrototype,
            DocumentFragment => realm.DocumentFragmentPrototype ?? realm.NodePrototype ?? realm.ObjectPrototype,
            DocumentType => realm.DocumentTypePrototype ?? realm.NodePrototype ?? realm.ObjectPrototype,
            _ => realm.NodePrototype ?? realm.ObjectPrototype,
        };
        var wrapper = node is Document doc
            ? new JsDocumentWrapper(proto, doc, realm)
            : new JsObject(proto);
        EventTargetBinding.BindWrapper(wrapper, node);
        cache.Add(node, wrapper);
        return wrapper;
    }

    // Pick the element's real per-interface prototype so instanceof and
    // Object.getPrototypeOf hold structurally. HTML elements resolve through the
    // realm's tag→interface map (falling back to HTMLUnknownElement). An SVG
    // element takes the interface bound to its C# type, or SVGElement for an
    // unknown local name. MathML elements use MathMLElement; other namespaces
    // keep Element.prototype.
    private static JsObject SelectElementPrototype(JsRealm realm, Element element)
    {
        if (element.Namespace == Element.HtmlNamespace)
        {
            if (realm.HtmlInterfacePrototypesByTag is { } map
                && map.TryGetValue(element.LocalName, out var proto))
            {
                return proto;
            }

            // A valid custom element name has the HTMLElement interface until
            // it is upgraded; a failed creation is an HTMLUnknownElement.
            if (element.CustomElementState is not (CustomElementState.Uncustomized or CustomElementState.Failed)
                && realm.HtmlElementPrototype is { } htmlElementPrototype)
            {
                return htmlElementPrototype;
            }

            return realm.HtmlUnknownElementPrototype
                ?? realm.HtmlElementPrototype
                ?? realm.ElementPrototype
                ?? realm.ObjectPrototype;
        }

        if (element is Dom.Svg.SvgElement
            && IdlInterfaces.PrototypeBelow(realm, element.GetType(), typeof(Dom.Svg.SvgElement)) is { } svgPrototype)
        {
            return svgPrototype;
        }

        if (NodeBindings.ElementPrototypesByNamespace.TryGetValue(realm, out var byNamespace)
            && byNamespace.TryGetValue(element.Namespace, out var namespaceProto))
        {
            return namespaceProto;
        }

        return realm.ElementPrototype ?? realm.ObjectPrototype;
    }

    /// <summary>Wrap an <see cref="AttrNode"/> in a JS object bound to the
    /// Attr prototype. Uses the same node cache so identity is stable.</summary>
    public static JsObject WrapAttr(JsRealm realm, AttrNode attr) => WrapNode(realm, attr);

    /// <summary>Resolve the host <see cref="AttrNode"/> from a JS wrapper, or null.</summary>
    public static AttrNode? UnwrapAttr(JsValue v) => UnwrapNode(v) as AttrNode;

    /// <summary>Wrap a node with an explicit prototype (used by constructors that
    /// create detached nodes where the default prototype-selection heuristic would
    /// pick the wrong type — e.g. <c>new Text("…")</c> creates a Text with
    /// TextPrototype, not the generic NodePrototype).</summary>
    public static JsObject WrapWithProto(JsRealm realm, Node node, JsObject proto)
    {
        ArgumentNullException.ThrowIfNull(realm);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(proto);
        var cache = NodeCachesPerRealm.GetValue(realm, _ => new ConditionalWeakTable<Node, JsObject>());
        if (cache.TryGetValue(node, out var existing))
        {
            return existing;
        }

        var wrapper = new JsObject(proto);
        EventTargetBinding.BindWrapper(wrapper, node);
        cache.Add(node, wrapper);
        return wrapper;
    }

    /// <summary>Resolve the host <see cref="Node"/> backing a JS wrapper, or
    /// null when the object is not a wrapped DOM node.</summary>
    public static Node? UnwrapNode(JsValue v) =>
        EventTargetBinding.ResolveHost(v) as Node;

    public static Element? UnwrapElement(JsValue v) => UnwrapNode(v) as Element;
    public static Document? UnwrapDocument(JsValue v) => UnwrapNode(v) as Document;

    /// <summary>Convenience for proto methods: returns null when <c>this</c> is
    /// not a wrapped node of the expected type.</summary>
    internal static T? UnwrapAs<T>(JsValue v) where T : class => EventTargetBinding.ResolveHost(v) as T;

    /// <summary>Build a plain JS object representing an <see cref="Attr"/> value.
    /// Attr is not a Node in DOM4+, so we create a simple bag with the relevant
    /// properties (name, localName, value, namespaceURI, prefix, ownerElement,
    /// specified) — sufficient for the WPT attribute accessor tests.</summary>
    public static JsObject WrapAttr(JsRealm realm, Attr attr, Element? ownerElement = null)
    {
        var o = new JsObject(realm.ObjectPrototype);
        // Compute localName and prefix from the qualified name (e.g. "xml:lang" → prefix="xml", localName="lang")
        var name = attr.Name;
        string? prefix = null;
        string localName = name;
        var colon = name.IndexOf(':');
        if (colon > 0) { prefix = name[..colon]; localName = name[(colon + 1)..]; }
        o.Set("name", JsValue.String(name));
        o.Set("localName", JsValue.String(localName));
        o.Set("value", JsValue.String(attr.Value ?? ""));
        o.Set("namespaceURI", attr.Namespace is null ? JsValue.Null : JsValue.String(attr.Namespace));
        o.Set("prefix", prefix is null ? JsValue.Null : JsValue.String(prefix));
        o.Set("specified", JsValue.True);
        if (ownerElement is not null)
        {
            o.Set("ownerElement", JsValue.Object(DomWrappers.Wrap(realm, ownerElement)));
        }
        else
        {
            o.Set("ownerElement", JsValue.Null);
        }

        return o;
    }
}

/// <summary>
/// Exotic JS object backing a <c>Document</c> wrapper: a legacy platform object
/// with named properties (HTML §3.1.5). <c>document[name]</c> / <c>name in
/// document</c> resolve to the named <c>embed</c>/<c>form</c>/<c>iframe</c>/
/// <c>img</c>/<c>object</c> element(s) — a single iframe yields its content
/// window, a single other element yields the element, several yield an
/// HTMLCollection — but only when the name is not already an own/prototype
/// property (so document methods and attributes still win).
/// </summary>
internal sealed class JsDocumentWrapper : JsObject
{
    private readonly Document _doc;
    private readonly JsRealm _realm;

    public JsDocumentWrapper(JsObject proto, Document doc, JsRealm realm) : base(proto)
    {
        _doc = doc;
        _realm = realm;
    }

    private static bool NameAccessible(Element e) =>
        e.Namespace == Element.HtmlNamespace
        && e.LocalName is "embed" or "form" or "iframe" or "img" or "object"
        && !string.IsNullOrEmpty(e.GetAttribute("name"));

    // id grants a named property for object elements, and for img elements that
    // also carry a name attribute.
    private static bool IdAccessible(Element e) =>
        e.Namespace == Element.HtmlNamespace
        && !string.IsNullOrEmpty(e.GetAttribute("id"))
        && (e.LocalName == "object"
            || (e.LocalName == "img" && !string.IsNullOrEmpty(e.GetAttribute("name"))));

    private List<Element> NamedElements(string name)
    {
        var result = new List<Element>();
        if (string.IsNullOrEmpty(name))
        {
            return result;
        }

        foreach (var e in _doc.DescendantElements())
        {
            if ((NameAccessible(e) && e.GetAttribute("name") == name)
                || (IdAccessible(e) && e.GetAttribute("id") == name))
            {
                result.Add(e);
            }
        }

        return result;
    }

    private JsValue NamedValue(string lookupName, List<Element> matches)
    {
        if (matches.Count == 1)
        {
            var el = matches[0];
            if (el.LocalName == "iframe" && el.Namespace == Element.HtmlNamespace)
            {
                return JsValue.Object(IFrameBinding.EnsureContentWindow(_realm, IFrameBinding.EnsureContext(el)));
            }

            return JsValue.Object(DomWrappers.Wrap(_realm, el));
        }
        // Several matches → a live HTMLCollection re-evaluated on access, keyed by
        // the SAME name the property was looked up under — not a name/id guessed
        // off the first match, which could rebuild the collection for a different
        // key when an element's id and name differ.
        return NodeBindings.BuildHtmlCollection(_realm, () => NamedElements(lookupName));
    }

    private bool ShadowedByPrototype(string name)
    {
        for (var p = GetPrototypeOf(); p is not null; p = p.GetPrototypeOf())
        {
            if (p.HasOwn(name))
            {
                return true;
            }
        }

        return false;
    }

    // The VM resolves property reads and the `in` operator through
    // GetOwnPropertyDescriptor, so the named-property lookup lives here. A named
    // property is exposed only when it is not an own data property and not
    // shadowed by anything on the prototype chain (no [LegacyOverrideBuiltins]).
    public override PropertyDescriptor? GetOwnPropertyDescriptor(string name)
    {
        if (base.GetOwnPropertyDescriptor(name) is { } own)
        {
            return own;
        }

        if (ShadowedByPrototype(name))
        {
            return null;
        }

        var matches = NamedElements(name);
        if (matches.Count == 0)
        {
            return null;
        }

        return PropertyDescriptor.Data(NamedValue(name, matches), writable: true, enumerable: true, configurable: true);
    }

    public override JsValue Get(string name)
    {
        // An own property (expando) wins even when its value is undefined — decide
        // ownership via HasOwn, not the returned value, so `document.foo = undefined`
        // is not later overridden by a named element called "foo".
        if (base.HasOwn(name))
        {
            return base.Get(name);
        }

        if (!ShadowedByPrototype(name) && NamedElements(name) is { Count: > 0 } matches)
        {
            return NamedValue(name, matches);
        }

        return base.Get(name); // prototype / built-ins (getElementById, …) resolve here
    }

    public override bool HasOwn(string name)
    {
        if (base.HasOwn(name))
        {
            return true;
        }

        return !ShadowedByPrototype(name) && NamedElements(name).Count > 0;
    }

    // The supported property names (HTML §3.1.5): the name of each accessible
    // embed/form/iframe/img/object and the id of each accessible object / named
    // img, in tree order, de-duplicated and not shadowed by a prototype property.
    private IEnumerable<string> SupportedNames()
    {
        // Suppress names that already exist as an own (expando) property: those win
        // (GetOwnPropertyDescriptor returns the own property first), so emitting the
        // supported name too would put a duplicate in the own-key list.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in _doc.DescendantElements())
        {
            if (NameAccessible(e) && e.GetAttribute("name") is { Length: > 0 } n
                && !base.HasOwn(n) && !ShadowedByPrototype(n) && seen.Add(n))
            {
                yield return n;
            }

            if (IdAccessible(e) && e.GetAttribute("id") is { Length: > 0 } id
                && !base.HasOwn(id) && !ShadowedByPrototype(id) && seen.Add(id))
            {
                yield return id;
            }
        }
    }

    // Legacy platform objects enumerate supported property names BEFORE ordinary
    // own (expando) keys; Keys and OwnPropertyKeys must agree on that order.
    public override IEnumerable<string> Keys
    {
        get
        {
            foreach (var n in SupportedNames())
            {
                yield return n;
            }

            foreach (var k in base.Keys)
            {
                yield return k;
            }
        }
    }

    public override IEnumerable<Starling.Js.Runtime.JsPropertyKey> OwnPropertyKeys
    {
        get
        {
            foreach (var n in SupportedNames())
            {
                yield return Starling.Js.Runtime.JsPropertyKey.String(n);
            }

            foreach (var k in base.OwnPropertyKeys)
            {
                yield return k;
            }
        }
    }
}

/// <summary>
/// Exotic JS object backing <c>element.dataset</c> (HTML §2.7.3 DOMStringMap).
/// Property reads/writes delegate to the element's <c>data-*</c> attributes.
/// Name mapping: camelCase property ↔ "data-" + kebab-case attribute name.
/// </summary>
internal sealed class JsDatasetObject : JsObject
{
    private readonly Element _element;

    public JsDatasetObject(JsObject proto, Element element) : base(proto)
    {
        _element = element;
    }

    // camelCase → data-kebab-case
    private static string PropToAttr(string name)
    {
        var sb = new System.Text.StringBuilder("data-");
        foreach (var c in name)
        {
            if (char.IsUpper(c)) { sb.Append('-'); sb.Append(char.ToLowerInvariant(c)); }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    // data-kebab-case → camelCase
    private static string AttrToProp(string attr)
    {
        // Strip "data-" prefix
        if (!attr.StartsWith("data-", StringComparison.OrdinalIgnoreCase))
        {
            return attr;
        }

        var kebab = attr[5..];
        var sb = new System.Text.StringBuilder(kebab.Length);
        var upper = false;
        foreach (var c in kebab)
        {
            if (c == '-') { upper = true; continue; }
            sb.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }
        return sb.ToString();
    }

    public override JsValue Get(string name)
    {
        var attr = _element.GetAttribute(PropToAttr(name));
        return attr is not null ? JsValue.String(attr) : base.Get(name);
    }

    public override void Set(string name, JsValue value)
    {
        _element.SetAttribute(PropToAttr(name), JsValue.ToStringValue(value));
    }

    public override bool DefineOwnProperty(string name, PropertyDescriptor desc)
    {
        if (desc.IsAccessor)
        {
            return base.DefineOwnProperty(name, desc);
        }

        _element.SetAttribute(PropToAttr(name), JsValue.ToStringValue(desc.Value));
        return true;
    }

    public override PropertyDescriptor? GetOwnPropertyDescriptor(string name)
    {
        var attr = _element.GetAttribute(PropToAttr(name));
        if (attr is not null)
        {
            return PropertyDescriptor.Data(JsValue.String(attr), writable: true, enumerable: true, configurable: true);
        }

        return base.GetOwnPropertyDescriptor(name);
    }

    public override bool Has(string name)
    {
        if (_element.HasAttribute(PropToAttr(name)))
        {
            return true;
        }

        return base.Has(name);
    }

    public override bool HasOwn(string name)
    {
        if (_element.HasAttribute(PropToAttr(name)))
        {
            return true;
        }

        return base.HasOwn(name);
    }

    public override bool Delete(string name)
    {
        if (_element.HasAttribute(PropToAttr(name)))
        {
            _element.RemoveAttribute(PropToAttr(name));
            return true;
        }
        return base.Delete(name);
    }

    public override IEnumerable<string> EnumerableKeys()
    {
        foreach (var attr in _element.Attributes)
        {
            if (attr.Name.StartsWith("data-", StringComparison.OrdinalIgnoreCase))
            {
                yield return AttrToProp(attr.Name);
            }
        }
    }

    public override IEnumerable<string> Keys =>
        EnumerableKeys().Concat(base.Keys);
}
