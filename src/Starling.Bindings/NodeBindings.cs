using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Starling.Css.Cssom;
using Starling.Dom;
using Starling.Html;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// Installs the Node, Element and Document prototypes after EventTarget.
/// </summary>
public static class NodeBindings
{
    // Per-realm CharacterData / Text / Comment / etc. prototypes, stored so
    // DomWrappers.WrapNode can route wrappers to the correct prototype chain.
    // The tuple holds (TextProto, CommentProto, CDataProto, DocFragProto, PIProto).
    private static readonly ConditionalWeakTable<JsRealm, CharDataProtos> CharDataProtosPerRealm = new();

    // Per-realm prototypes for non-HTML element namespaces (SVGElement,
    // MathMLElement), consulted by DomWrappers when wrapping an element.
    internal static readonly ConditionalWeakTable<JsRealm, FrozenDictionary<string, JsObject>> ElementPrototypesByNamespace = new();

    internal static JsObject? CharDataProtoFor(JsRealm realm, Node node)
    {
        if (!CharDataProtosPerRealm.TryGetValue(realm, out var p))
        {
            return null;
        }

        return node switch
        {
            Text => p.TextProto,
            CData => p.CDataProto,
            Comment => p.CommentProto,
            ProcessingInstruction => p.PIProto,
            DocumentFragment => p.DocFragProto,
            CharacterData => p.CharDataProto,
            _ => null,
        };
    }

    public static void Install(JsRealm realm)
    {
        ArgumentNullException.ThrowIfNull(realm);
        if (realm.NodePrototype is not null)
        {
            return; // idempotent
        }

        if (realm.EventTargetPrototype is null)
        {
            throw new InvalidOperationException("EventTargetBinding.Install must run before NodeBindings.Install");
        }

        InstallNode(realm);
        InstallAttr(realm);           // WPT-05: Attr extends Node
        InstallCharacterData(realm);  // WPT-03: CharacterData / Text / Comment / PI prototype hierarchy
        InstallElement(realm);
        InstallDocument(realm);

        TraversalBindings.Install(realm);
        DomTreeBindings.Install(realm);
        HtmlDomBindings.Install(realm);
    }

    /// <summary>The effects of a write to a reflected attribute other than the
    /// attribute change, such as "prepare a script" for <c>script.src</c>.</summary>
    internal static void AfterReflectedAttributeSet(JsRealm realm, Element e, string attr) =>
        MaybeTriggerScriptSrc(realm, e, attr);

    // =====================================================================
    //                              Node
    // =====================================================================
    private static void InstallNode(JsRealm realm)
    {
        var nodeProto = new JsObject(realm.EventTargetPrototype);
        realm.NodePrototype = nodeProto;

        // ---- ChildNode + ParentNode mixins (DOM §4.2.1). Defined on Node.prototype
        // so Element/CharacterData/etc. inherit them; node-or-string args coerce to
        // Text nodes. Built on the host insert/remove primitives.
        EventTargetBinding.DefineMethod(realm, nodeProto, "before", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is { ParentNode: { } parent } node)
            {
                foreach (var n in CoerceNodes(realm, node, args))
                {
                    parent.InsertBefore(n, node);
                }
            }

            return JsValue.Undefined;
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, nodeProto, "after", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is { ParentNode: { } parent } node)
            {
                var refNode = node.NextSibling;
                foreach (var n in CoerceNodes(realm, node, args))
                {
                    parent.InsertBefore(n, refNode);
                }
            }
            return JsValue.Undefined;
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, nodeProto, "replaceWith", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is { ParentNode: { } parent } node)
            {
                var refNode = node.NextSibling;
                var nodes = CoerceNodes(realm, node, args);
                node.RemoveFromParent();
                foreach (var n in nodes)
                {
                    parent.InsertBefore(n, refNode);
                }
            }
            return JsValue.Undefined;
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, nodeProto, "remove", (thisV, _) =>
        {
            DomWrappers.UnwrapNode(thisV)?.RemoveFromParent();
            return JsValue.Undefined;
        }, length: 0);
        EventTargetBinding.DefineMethod(realm, nodeProto, "append", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is { } node)
            {
                foreach (var n in CoerceNodes(realm, node, args))
                {
                    node.AppendChild(n);
                }
            }

            return JsValue.Undefined;
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, nodeProto, "prepend", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is { } node)
            {
                var refNode = node.FirstChild;
                foreach (var n in CoerceNodes(realm, node, args))
                {
                    node.InsertBefore(n, refNode);
                }
            }
            return JsValue.Undefined;
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, nodeProto, "replaceChildren", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is { } node)
            {
                var nodes = CoerceNodes(realm, node, args);
                while (node.FirstChild is { } c)
                {
                    c.RemoveFromParent();
                }

                foreach (var n in nodes)
                {
                    node.AppendChild(n);
                }
            }
            return JsValue.Undefined;
        }, length: 1);

        // Node.moveBefore(node, child) — atomic move within this parent (DOM
        // moveBefore proposal). Modeled as remove-then-insert; returns undefined.
        EventTargetBinding.DefineMethod(realm, nodeProto, "moveBefore", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is { } parent && args.Length > 0 && DomWrappers.UnwrapNode(args[0]) is { } node)
            {
                var refNode = args.Length > 1 ? DomWrappers.UnwrapNode(args[1]) : null;
                node.RemoveFromParent();
                parent.InsertBefore(node, refNode);
            }
            return JsValue.Undefined;
        }, length: 2);

        // ---- CharacterData mixin (DOM §4.9) — exposed on Node.prototype so
        // Text/Comment/CData/ProcessingInstruction inherit them. Methods that
        // don't apply to non-CharacterData nodes simply return undefined.
        EventTargetBinding.DefineAccessor(realm, nodeProto, "data",
            (thisV, _) => DomWrappers.UnwrapNode(thisV) is CharacterData cd
                ? JsValue.String(cd.Data) : JsValue.Undefined,
            (thisV, args) =>
            {
                if (DomWrappers.UnwrapNode(thisV) is CharacterData cd)
                {
                    cd.Data = args.Length > 0 ? JsValue.ToStringValue(args[0]) : "";
                }

                return JsValue.Undefined;
            });
        EventTargetBinding.DefineAccessor(realm, nodeProto, "length",
            (thisV, _) => DomWrappers.UnwrapNode(thisV) is CharacterData cd
                ? JsValue.Number(cd.Data.Length) : JsValue.Undefined);
        EventTargetBinding.DefineMethod(realm, nodeProto, "substringData", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is not CharacterData cd)
            {
                return JsValue.Undefined;
            }

            var offset = args.Length > 0 ? (int)JsValue.ToNumber(args[0]) : 0;
            var count = args.Length > 1 ? (int)JsValue.ToNumber(args[1]) : 0;
            offset = Math.Max(0, Math.Min(offset, cd.Data.Length));
            count = Math.Max(0, Math.Min(count, cd.Data.Length - offset));
            return JsValue.String(cd.Data.Substring(offset, count));
        }, length: 2);
        EventTargetBinding.DefineMethod(realm, nodeProto, "appendData", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is CharacterData cd)
            {
                var s = args.Length > 0 ? JsValue.ToStringValue(args[0]) : "";
                var at = cd.Data.Length;
                cd.Data += s;
                Starling.Dom.DomRange.OnReplaceData(cd, at, 0, s.Length);
            }
            return JsValue.Undefined;
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, nodeProto, "insertData", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is not CharacterData cd)
            {
                return JsValue.Undefined;
            }

            var offset = args.Length > 0 ? (int)JsValue.ToNumber(args[0]) : 0;
            var s = args.Length > 1 ? JsValue.ToStringValue(args[1]) : "";
            offset = Math.Max(0, Math.Min(offset, cd.Data.Length));
            cd.Data = cd.Data[..offset] + s + cd.Data[offset..];
            Starling.Dom.DomRange.OnReplaceData(cd, offset, 0, s.Length);
            return JsValue.Undefined;
        }, length: 2);
        EventTargetBinding.DefineMethod(realm, nodeProto, "deleteData", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is not CharacterData cd)
            {
                return JsValue.Undefined;
            }

            var offset = args.Length > 0 ? (int)JsValue.ToNumber(args[0]) : 0;
            var count = args.Length > 1 ? (int)JsValue.ToNumber(args[1]) : 0;
            offset = Math.Max(0, Math.Min(offset, cd.Data.Length));
            count = Math.Max(0, Math.Min(count, cd.Data.Length - offset));
            cd.Data = cd.Data[..offset] + cd.Data[(offset + count)..];
            Starling.Dom.DomRange.OnReplaceData(cd, offset, count, 0);
            return JsValue.Undefined;
        }, length: 2);
        EventTargetBinding.DefineMethod(realm, nodeProto, "replaceData", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is not CharacterData cd)
            {
                return JsValue.Undefined;
            }

            if (args.Length < 3)
            {
                throw new JsThrow(realm.NewTypeError("replaceData requires 3 arguments"));
            }

            var offset = CdataOffset(args[0]);
            var count = CdataOffset(args[1]);
            var s = JsValue.ToStringValue(args[2]);
            var len = cd.Data.Length;
            if (offset > len)
            {
                throw DomExceptionBinding.Throw(realm, "IndexSizeError", $"Offset {offset} is outside the data length {len}");
            }

            var o = (int)offset;
            var realCount = (int)Math.Min(count, len - o);
            cd.Data = cd.Data[..o] + s + cd.Data[(o + realCount)..];
            Starling.Dom.DomRange.OnReplaceData(cd, o, realCount, s.Length);
            return JsValue.Undefined;
        }, length: 3);
        // Text.splitText(offset) — splits text node at offset. Live-Range
        // adjustment per DOM §5.3.4 "split a Text node": the second half
        // moves to a new node, so ranges whose container is the original
        // text with offset > splitOffset must re-target the new node.
        EventTargetBinding.DefineMethod(realm, nodeProto, "splitText", (thisV, args) =>
        {
            if (DomWrappers.UnwrapNode(thisV) is not Text text)
            {
                return JsValue.Null;
            }

            var offset = args.Length > 0 ? (int)JsValue.ToNumber(args[0]) : 0;
            offset = Math.Max(0, Math.Min(offset, text.Data.Length));
            var newText = (text.OwnerDocument ?? new Document()).CreateTextNode(text.Data[offset..]);
            text.Data = text.Data[..offset];
            text.ParentNode?.InsertBefore(newText, text.NextSibling);
            Starling.Dom.DomRange.OnSplitText(text, newText, offset);
            return JsValue.Object(DomWrappers.Wrap(realm, newText));
        }, length: 1);
        // Text.wholeText — concatenation of adjacent text nodes. Simple approximation.
        EventTargetBinding.DefineAccessor(realm, nodeProto, "wholeText",
            (thisV, _) => DomWrappers.UnwrapNode(thisV) is Text t ? JsValue.String(t.Data) : JsValue.Undefined);

        var nodeCtor = new JsNativeFunction(realm, "Node", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        nodeCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(nodeProto), writable: false, enumerable: false, configurable: false));
        nodeProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(nodeCtor), writable: true, enumerable: false, configurable: true));

        realm.NodeConstructor = nodeCtor;
        realm.GlobalObject.DefineOwnProperty("Node",
            PropertyDescriptor.Data(JsValue.Object(nodeCtor), writable: true, enumerable: false, configurable: true));
    }

    // =====================================================================
    //                             Element
    // =====================================================================
    private static void InstallElement(JsRealm realm)
    {
        var elProto = new JsObject(realm.NodePrototype);
        realm.ElementPrototype = elProto;

        InstallFormControlAccessors(realm, elProto);
        EventTargetBinding.DefineMethod(realm, elProto, "appendChild", (thisV, args) =>
        {
            // Inherits from Node — re-stamped here so JS-level instanceof tests
            // see the property on Element.prototype too. Reuse Node impl via lookup.
            return CallInherited(realm, thisV, args, realm.NodePrototype!, "appendChild");
        }, length: 1);
        var elCtor = new JsNativeFunction(realm, "Element", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        elCtor.SetPrototypeOf(realm.NodeConstructor);
        elCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(elProto), writable: false, enumerable: false, configurable: false));
        elProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(elCtor), writable: true, enumerable: false, configurable: true));
        realm.ElementConstructor = elCtor;
        realm.GlobalObject.DefineOwnProperty("Element",
            PropertyDescriptor.Data(JsValue.Object(elCtor), writable: true, enumerable: false, configurable: true));

        // HTMLElement.prototype — the base of every HTML element's real
        // interface chain (→ Element → Node → EventTarget → Object).
        var htmlElProto = new JsObject(elProto);
        var htmlElCtor = new JsNativeFunction(realm, "HTMLElement", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        htmlElCtor.SetPrototypeOf(realm.ElementConstructor);
        htmlElCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(htmlElProto), writable: false, enumerable: false, configurable: false));
        htmlElProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(htmlElCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("HTMLElement",
            PropertyDescriptor.Data(JsValue.Object(htmlElCtor), writable: true, enumerable: false, configurable: true));
        realm.HtmlElementPrototype = htmlElProto;
        realm.HtmlElementConstructor = htmlElCtor;

        // The HTML element interfaces, their parents and their tag names come from
        // Web IDL and the webref element list: Generated/DeclarativeMembers.g.cs.
        // DomWrappers.WrapNode reads the tag→prototype map.
        var protosByInterface = new Dictionary<string, JsObject>(StringComparer.Ordinal)
        {
            ["HTMLElement"] = htmlElProto,
        };
        foreach (var (interfaceName, parent) in Generated.DeclarativeMembersGenerated.HtmlInterfaces)
        {
            // The interface object inherits from the interface object of the parent.
            var parentPrototype = protosByInterface[parent];
            protosByInterface[interfaceName] = InstallElementInterface(realm, parentPrototype, interfaceName,
                parentPrototype.Get("constructor").AsObject);
        }

        var tagMap = new Dictionary<string, JsObject>(Generated.DeclarativeMembersGenerated.HtmlTags.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var (tag, interfaceName) in Generated.DeclarativeMembersGenerated.HtmlTags)
        {
            tagMap[tag] = protosByInterface[interfaceName];
        }

        // An HTML element with a tag that is not in the map is an HTMLUnknownElement.
        realm.HtmlUnknownElementPrototype = protosByInterface["HTMLUnknownElement"];

        // SVG 2 SVGElement and MathML Core MathMLElement: the base
        // interfaces of non-HTML elements. Frameworks test `el instanceof
        // SVGElement` (Vue picks its SVG renderer that way), so both must exist
        // even before their per-tag interfaces are modeled.
        var svgProto = InstallElementInterface(realm, elProto, "SVGElement", elCtor);

        // SVG 2 SVGAElement.relList. Starling has no SVGAElement interface yet, so
        // the member is on SVGElement.prototype and applies to the "a" element only.
        // The relList of the HTML interfaces is in Generated/DeclarativeMembers.g.cs.
        EventTargetBinding.DefineAccessor(realm, svgProto, "relList", (thisV, _) =>
        {
            if (DomWrappers.UnwrapElement(thisV) is not { LocalName: "a" } e || thisV.AsObject is not { } w)
            {
                return JsValue.Undefined;
            }

            var hit = w.Get("__relList__");
            if (!hit.IsUndefined)
            {
                return hit;
            }

            var list = IdlInterfaces.Wrap(realm, e.TokenListFor("rel"));
            w.Set("__relList__", list);
            return list;
        });

        ElementPrototypesByNamespace.AddOrUpdate(realm, new Dictionary<string, JsObject>(StringComparer.Ordinal)
        {
            ["http://www.w3.org/2000/svg"] = svgProto,
            ["http://www.w3.org/1998/Math/MathML"] = InstallElementInterface(realm, elProto, "MathMLElement", elCtor),
        }.ToFrozenDictionary(StringComparer.Ordinal));
        realm.HtmlInterfacePrototypesByTag = tagMap.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static JsObject InstallElementInterface(
        JsRealm realm,
        JsObject parentPrototype,
        string interfaceName,
        JsObject? parentConstructor = null)
    {
        var proto = new JsObject(parentPrototype);
        var ctor = new JsNativeFunction(realm, interfaceName, 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        ctor.SetPrototypeOf(parentConstructor ?? realm.HtmlElementConstructor ?? realm.ElementConstructor);
        ctor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(proto), writable: false, enumerable: false, configurable: false));
        proto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty(interfaceName,
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));
        return proto;
    }

    // =====================================================================
    //                            Document
    // =====================================================================
    private static void InstallDocument(JsRealm realm)
    {
        var docProto = new JsObject(realm.NodePrototype);
        realm.DocumentPrototype = docProto;

        // DOM §4.4 — a Document node's textContent is null (overrides Node's
        // descendant-text concatenation); setting it is a no-op.
        EventTargetBinding.DefineAccessor(realm, docProto, "textContent",
            (_, _) => JsValue.Null, (_, _) => JsValue.Undefined);
        TraversalBindings.InstallNodeFilter(realm);

        // DOM §4.5 — "new Document()" creates an XML document (no HTML semantics).
        // Not blocked in the spec; creating a Document via the constructor is valid.
        var docCtor = new JsNativeFunction(realm, "Document", 0, (_, _) =>
        {
            // DOM §4.5 — new Document() creates a new empty XML document.
            var doc = new Document();
            return JsValue.Object(DomWrappers.Wrap(realm, doc));
        }, isConstructor: true);
        docCtor.SetPrototypeOf(realm.NodeConstructor!);
        docCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(docProto), writable: false, enumerable: false, configurable: false));
        docProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(docCtor), writable: true, enumerable: false, configurable: true));
        realm.DocumentConstructor = docCtor;
        realm.GlobalObject.DefineOwnProperty("Document",
            PropertyDescriptor.Data(JsValue.Object(docCtor), writable: true, enumerable: false, configurable: true));

        // XMLDocument (DOM §4.5) — the interface of a document produced by
        // createDocument / DOMParser XML parsing. Its prototype inherits from
        // Document.prototype; a non-HTML Document wraps with it.
        var xmlDocProto = new JsObject(docProto);
        realm.XmlDocumentPrototype = xmlDocProto;
        var xmlDocCtor = new JsNativeFunction(realm, "XMLDocument", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        xmlDocCtor.SetPrototypeOf(docCtor);
        xmlDocCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(xmlDocProto), writable: false, enumerable: false, configurable: false));
        xmlDocProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(xmlDocCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("XMLDocument",
            PropertyDescriptor.Data(JsValue.Object(xmlDocCtor), writable: true, enumerable: false, configurable: true));
        // HTMLDocument is an alias for Document (HTML §3.1).
        realm.GlobalObject.DefineOwnProperty("HTMLDocument",
            PropertyDescriptor.Data(JsValue.Object(docCtor), writable: true, enumerable: false, configurable: true));
        var domImplProto = new JsObject(realm.ObjectPrototype);
        var domImplCtor = new JsNativeFunction(realm, "DOMImplementation", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        domImplCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(domImplProto), writable: false, enumerable: false, configurable: false));
        realm.GlobalObject.DefineOwnProperty("DOMImplementation",
            PropertyDescriptor.Data(JsValue.Object(domImplCtor), writable: true, enumerable: false, configurable: true));
    }

    // ---- helpers ---------------------------------------------------------

    internal static string DocumentBaseUri(JsRealm realm, Document doc)
    {
        var documentUrl = WindowBinding.UrlFor(realm, doc);
        foreach (var el in doc.GetElementsByTagName("base"))
        {
            var href = el.GetAttribute("href");
            if (string.IsNullOrWhiteSpace(href))
            {
                continue;
            }

            if (Uri.TryCreate(href, UriKind.Absolute, out var absolute))
            {
                return absolute.ToString();
            }

            if (Uri.TryCreate(documentUrl, UriKind.Absolute, out var baseUri)
                && Uri.TryCreate(baseUri, href, out var resolved))
            {
                return resolved.ToString();
            }

            break;
        }
        return documentUrl;
    }

    /// <summary>Build a real <see cref="JsArray"/> snapshot of a DOM result list.
    /// <para>Spec note: <c>Element.children</c>, <c>Element.childNodes</c>,
    /// <c>Document.getElementsByTagName</c>, and
    /// <c>Document.getElementsByClassName</c> are spec'd as <em>live</em>
    /// collections (HTMLCollection / NodeList). We simplify to a snapshot
    /// <see cref="JsArray"/>; the live-collection plumbing is a separate
    /// follow-up. <c>Document.querySelectorAll</c> is spec'd as a static
    /// NodeList, so a snapshot array is spec-correct there.</para></summary>
    internal static JsValue MakeArray(JsRealm realm, IReadOnlyList<JsValue> items)
    {
        var arr = new JsArray(realm, items);
        return JsValue.Object(arr);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsRealm, JsObject> HtmlCollectionProtos = new();

    private static JsObject HtmlCollectionProto(JsRealm realm)
    {
        if (HtmlCollectionProtos.TryGetValue(realm, out var proto))
        {
            return proto;
        }

        proto = new JsObject(realm.ObjectPrototype);
        proto.DefineOwnProperty(Starling.Js.Intrinsics.SymbolCtor.ToStringTag,
            PropertyDescriptor.Data(JsValue.String("HTMLCollection"), writable: false, enumerable: false, configurable: true));
        // length is a read-only accessor on the prototype (per WebIDL it is an
        // interface attribute, NOT an own property of the instance), so
        // collection.hasOwnProperty("length") is false and it never appears in the
        // instance's own-key list.
        EventTargetBinding.DefineAccessor(realm, proto, "length",
            (thisV, _) => JsValue.Number(IdlInterfaces.Unwrap<HtmlCollection>(thisV)?.Length ?? 0));
        EventTargetBinding.DefineMethod(realm, proto, "item", (thisV, args) =>
            IdlInterfaces.Unwrap<HtmlCollection>(thisV) is { } c && args.Length > 0
                ? IdlMarshal.Wrap(realm, c.Item((int)JsValue.ToNumber(args[0]))) : JsValue.Null, length: 1);
        EventTargetBinding.DefineMethod(realm, proto, "namedItem", (thisV, args) =>
            IdlInterfaces.Unwrap<HtmlCollection>(thisV) is { } c && args.Length > 0
                ? IdlMarshal.Wrap(realm, c.NamedItem(JsValue.ToStringValue(args[0]))) : JsValue.Null, length: 1);
        JsValue Iterate(JsValue thisV, JsValue[] _)
        {
            if (IdlInterfaces.Unwrap<HtmlCollection>(thisV) is { } c)
            {
                return Starling.Js.Intrinsics.IteratorIntrinsics.CreateArrayIterator(
                    realm, IdlMarshal.WrapNodeArray(realm, c.Items), Starling.Js.Intrinsics.ArrayIteratorKind.Value);
            }

            return JsValue.Undefined;
        }
        // HTMLCollection is iterable but, unlike NodeList, its WebIDL has no
        // value-iterator declaration — so it exposes @@iterator only, with no
        // named values/keys/entries/forEach methods (the WPT iterator test
        // checks `"values" in collection` is false).
        var iterFn = new JsNativeFunction(realm, "values", 0, Iterate, isConstructor: false);
        proto.DefineOwnProperty(Starling.Js.Intrinsics.SymbolCtor.Iterator,
            PropertyDescriptor.Data(JsValue.Object(iterFn), writable: true, enumerable: false, configurable: true));
        HtmlCollectionProtos.Add(realm, proto);
        return proto;
    }

    /// <summary>A live HTMLCollection over the elements yielded by <paramref name="source"/>.</summary>
    internal static JsValue BuildHtmlCollection(JsRealm realm, Func<IReadOnlyList<Element>> source)
        => JsValue.Object(CollectionsBindings.HTMLCollectionProperties.Wrap(realm, HtmlCollectionProto(realm), new(source)));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsRealm, JsObject> NodeListProtos = new();

    private static JsObject NodeListProto(JsRealm realm)
    {
        if (NodeListProtos.TryGetValue(realm, out var proto))
        {
            return proto;
        }
        // Reuse the global NodeList.prototype (installed by EventTargetBinding) so
        // `list instanceof NodeList` holds, then augment it with the interface
        // members. NodeList has an iterable<Node> declaration, so it exposes a full
        // value-iterator surface (values/keys/entries/forEach + @@iterator) — unlike
        // HTMLCollection.
        proto = realm.GlobalObject.Get("NodeList") is { IsObject: true } ctor
                && ctor.AsObject.Get("prototype") is { IsObject: true } p
            ? p.AsObject
            : new JsObject(realm.ObjectPrototype);
        proto.DefineOwnProperty(Starling.Js.Intrinsics.SymbolCtor.ToStringTag,
            PropertyDescriptor.Data(JsValue.String("NodeList"), writable: false, enumerable: false, configurable: true));
        // length is a read-only accessor on the prototype (WebIDL interface
        // attribute, not an own property of the instance).
        EventTargetBinding.DefineAccessor(realm, proto, "length",
            (thisV, _) => JsValue.Number(IdlInterfaces.Unwrap<DomNodeList>(thisV)?.Length ?? 0));
        EventTargetBinding.DefineMethod(realm, proto, "item", (thisV, args) =>
            IdlInterfaces.Unwrap<DomNodeList>(thisV) is { } c && args.Length > 0
                ? IdlMarshal.Wrap(realm, c.Item((int)JsValue.ToNumber(args[0]))) : JsValue.Null, length: 1);

        JsValue Iter(JsValue thisV, Starling.Js.Intrinsics.ArrayIteratorKind kind)
            => IdlInterfaces.Unwrap<DomNodeList>(thisV) is { } c
                ? Starling.Js.Intrinsics.IteratorIntrinsics.CreateArrayIterator(
                    realm, IdlMarshal.WrapNodeArray(realm, c.Items), kind)
                : JsValue.Undefined;
        EventTargetBinding.DefineMethod(realm, proto, "values",
            (t, _) => Iter(t, Starling.Js.Intrinsics.ArrayIteratorKind.Value), length: 0);
        EventTargetBinding.DefineMethod(realm, proto, "keys",
            (t, _) => Iter(t, Starling.Js.Intrinsics.ArrayIteratorKind.Key), length: 0);
        EventTargetBinding.DefineMethod(realm, proto, "entries",
            (t, _) => Iter(t, Starling.Js.Intrinsics.ArrayIteratorKind.KeyAndValue), length: 0);
        EventTargetBinding.DefineMethod(realm, proto, "forEach", (thisV, args) =>
        {
            if (IdlInterfaces.Unwrap<DomNodeList>(thisV) is { } c
                && args.Length > 0 && AbstractOperations.IsCallable(args[0]))
            {
                var fn = args[0];
                var thisArg = args.Length > 1 ? args[1] : JsValue.Undefined;
                var snapshot = c.Items.Select(n => IdlMarshal.Wrap(realm, n)).ToList();
                for (var i = 0; i < snapshot.Count; i++)
                {
                    AbstractOperations.Call(realm.ActiveVm, fn, thisArg,
                        new[] { snapshot[i], JsValue.Number(i), thisV });
                }
            }
            return JsValue.Undefined;
        }, length: 1);
        // @@iterator === values (per the iterable<Node> declaration).
        proto.DefineOwnProperty(Starling.Js.Intrinsics.SymbolCtor.Iterator,
            PropertyDescriptor.Data(proto.Get("values"), writable: true, enumerable: false, configurable: true));

        NodeListProtos.Add(realm, proto);
        return proto;
    }

    /// <summary>A live NodeList over the nodes yielded by <paramref name="source"/>.</summary>
    internal static JsValue BuildNodeList(JsRealm realm, Func<IReadOnlyList<Node>> source)
        => JsValue.Object(CollectionsBindings.NodeListProperties.Wrap(realm, NodeListProto(realm), new(source)));

    private static void InstallFormControlAccessors(JsRealm realm, JsObject proto)
    {
        EventTargetBinding.DefineMethod(realm, proto, "serialize", (thisV, _) =>
            DomWrappers.UnwrapElement(thisV) is { LocalName: "form" } form ? JsValue.String(HtmlFormControls.UrlEncodedFormData(form)) : JsValue.String(""), length: 0);
        EventTargetBinding.DefineMethod(realm, proto, "autocompleteSuggestions", (thisV, _) =>
            DomWrappers.UnwrapElement(thisV) is { } e ? IdlMarshal.WrapStringArray(realm, HtmlFormControls.AutocompleteSuggestions(e)) : MakeArray(realm, Array.Empty<JsValue>()), length: 0);
    }

    internal static JsObject BuildValidityObject(JsRealm realm, FormValidityState validity)
    {
        var obj = new JsObject(realm.ObjectPrototype);
        obj.DefineOwnProperty("valueMissing", PropertyDescriptor.Data(JsValue.Boolean(validity.ValueMissing), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("typeMismatch", PropertyDescriptor.Data(JsValue.Boolean(validity.TypeMismatch), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("patternMismatch", PropertyDescriptor.Data(JsValue.Boolean(validity.PatternMismatch), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("tooLong", PropertyDescriptor.Data(JsValue.Boolean(validity.TooLong), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("tooShort", PropertyDescriptor.Data(JsValue.Boolean(validity.TooShort), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("rangeUnderflow", PropertyDescriptor.Data(JsValue.Boolean(validity.RangeUnderflow), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("rangeOverflow", PropertyDescriptor.Data(JsValue.Boolean(validity.RangeOverflow), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("stepMismatch", PropertyDescriptor.Data(JsValue.Boolean(validity.StepMismatch), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("badInput", PropertyDescriptor.Data(JsValue.Boolean(validity.BadInput), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("customError", PropertyDescriptor.Data(JsValue.Boolean(validity.CustomError), writable: false, enumerable: true, configurable: true));
        obj.DefineOwnProperty("valid", PropertyDescriptor.Data(JsValue.Boolean(validity.Valid), writable: false, enumerable: true, configurable: true));
        return obj;
    }

    /// <summary>Coerce ChildNode/ParentNode varargs to host nodes: a node arg
    /// passes through; anything else becomes a Text node (DOM §4.2.1).</summary>
    private static List<Node> CoerceNodes(JsRealm realm, Node context, JsValue[] args)
    {
        var doc = context.OwnerDocument ?? context as Document ?? new Document();
        var list = new List<Node>(args.Length);
        foreach (var a in args)
        {
            list.Add(DomWrappers.UnwrapNode(a) is { } n ? n : doc.CreateTextNode(JsValue.ToStringValue(a)));
        }

        return list;
    }

    // =====================================================================
    //                          CharacterData
    // =====================================================================
    /// <summary>WebIDL <c>unsigned long</c> conversion for CharacterData offsets
    /// (ToUint32): NaN/Infinity become 0, negatives wrap modulo 2^32. So
    /// -0x100000000 + 2 becomes 2 (in bounds), -1 becomes 4294967295 (clamped).</summary>
    private static long CdataOffset(JsValue v)
    {
        var d = JsValue.ToNumber(v);
        if (double.IsNaN(d) || double.IsInfinity(d))
        {
            return 0;
        }

        return unchecked((uint)(long)Math.Truncate(d));
    }

    private static void InstallCharacterData(JsRealm realm)
    {
        // CharacterData prototype inherits from Node.prototype.
        var cdProto = new JsObject(realm.NodePrototype!);
        realm.CharacterDataPrototype = cdProto;

        EventTargetBinding.DefineAccessor(realm, cdProto, "nodeValue",
            (thisV, _) => DomWrappers.UnwrapAs<CharacterData>(thisV) is { } cd ? JsValue.String(cd.Data) : JsValue.Null,
            (thisV, args) =>
            {
                if (DomWrappers.UnwrapAs<CharacterData>(thisV) is { } cd)
                {
                    var s = args.Length > 0 && !args[0].IsNullish ? JsValue.ToStringValue(args[0]) : "";
                    var oldLen = cd.Data.Length;
                    cd.Data = s;
                    Starling.Dom.DomRange.OnReplaceData(cd, 0, oldLen, s.Length);
                }
                return JsValue.Undefined;
            });
        EventTargetBinding.DefineAccessor(realm, cdProto, "textContent",
            (thisV, _) => DomWrappers.UnwrapAs<CharacterData>(thisV) is { } cd ? JsValue.String(cd.Data) : JsValue.String(""),
            (thisV, args) =>
            {
                if (DomWrappers.UnwrapAs<CharacterData>(thisV) is { } cd)
                {
                    var s = args.Length > 0 ? JsValue.ToStringValue(args[0]) : "";
                    var oldLen = cd.Data.Length;
                    cd.Data = s;
                    Starling.Dom.DomRange.OnReplaceData(cd, 0, oldLen, s.Length);
                }
                return JsValue.Undefined;
            });

        // CharacterData interface constructor (illegal per spec — abstract type).
        var cdCtor = new JsNativeFunction(realm, "CharacterData", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        cdCtor.SetPrototypeOf(realm.NodeConstructor!);
        cdCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(cdProto), writable: false, enumerable: false, configurable: false));
        cdProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(cdCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("CharacterData",
            PropertyDescriptor.Data(JsValue.Object(cdCtor), writable: true, enumerable: false, configurable: true));

        // Text prototype inherits from CharacterData.prototype.
        var textProto = new JsObject(cdProto);
        realm.TextPrototype = textProto;

        var textCtor = new JsNativeFunction(realm, "Text", 1, (_, args) =>
        {
            var data = args.Length > 0 ? JsValue.ToStringValue(args[0]) : "";
            // Create a detached text node (ownerDocument is null).
            var doc = realm.DocumentPrototype is not null
                ? new Document()
                : new Document();
            return JsValue.Object(DomWrappers.WrapWithProto(realm, new Text(data), textProto));
        }, isConstructor: true);
        textCtor.SetPrototypeOf(cdCtor);
        textCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(textProto), writable: false, enumerable: false, configurable: false));
        textProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(textCtor), writable: true, enumerable: false, configurable: true));
        realm.TextConstructor = textCtor;
        realm.GlobalObject.DefineOwnProperty("Text",
            PropertyDescriptor.Data(JsValue.Object(textCtor), writable: true, enumerable: false, configurable: true));

        // Comment prototype inherits from CharacterData.prototype.
        var commentProto = new JsObject(cdProto);
        realm.CommentPrototype = commentProto;
        var commentCtor = new JsNativeFunction(realm, "Comment", 1, (_, args) =>
        {
            var data = args.Length > 0 ? JsValue.ToStringValue(args[0]) : "";
            return JsValue.Object(DomWrappers.WrapWithProto(realm, new Comment(data), commentProto));
        }, isConstructor: true);
        commentCtor.SetPrototypeOf(cdCtor);
        commentCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(commentProto), writable: false, enumerable: false, configurable: false));
        commentProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(commentCtor), writable: true, enumerable: false, configurable: true));
        realm.CommentConstructor = commentCtor;
        realm.GlobalObject.DefineOwnProperty("Comment",
            PropertyDescriptor.Data(JsValue.Object(commentCtor), writable: true, enumerable: false, configurable: true));

        // ProcessingInstruction prototype inherits from CharacterData.prototype.
        var piProto = new JsObject(cdProto);
        realm.ProcessingInstructionPrototype = piProto;
        var piCtor = new JsNativeFunction(realm, "ProcessingInstruction", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        piCtor.SetPrototypeOf(cdCtor);
        piCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(piProto), writable: false, enumerable: false, configurable: false));
        piProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(piCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("ProcessingInstruction",
            PropertyDescriptor.Data(JsValue.Object(piCtor), writable: true, enumerable: false, configurable: true));

        // DocumentFragment inherits from Node.prototype.
        var dfProto = new JsObject(realm.NodePrototype!);
        realm.DocumentFragmentPrototype = dfProto;
        var dfCtor = new JsNativeFunction(realm, "DocumentFragment", 0, (_, _) =>
        {
            // DOM §4.7 — the DocumentFragment constructor creates a detached fragment.
            var doc = new Document();
            return JsValue.Object(DomWrappers.WrapWithProto(realm, doc.CreateDocumentFragment(), dfProto));
        }, isConstructor: true);
        dfCtor.SetPrototypeOf(realm.NodeConstructor!);
        dfCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(dfProto), writable: false, enumerable: false, configurable: false));
        dfProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(dfCtor), writable: true, enumerable: false, configurable: true));
        realm.DocumentFragmentConstructor = dfCtor;
        realm.GlobalObject.DefineOwnProperty("DocumentFragment",
            PropertyDescriptor.Data(JsValue.Object(dfCtor), writable: true, enumerable: false, configurable: true));

        // DOM §4.8 ShadowRoot interface object. This DOM has no shadow roots
        // (no attachShadow), so it has no instances, but frameworks test
        // `root instanceof ShadowRoot` unguarded (Vue's v-model does).
        var shadowRootProto = new JsObject(dfProto);
        var shadowRootCtor = MakeIllegalCtor(realm, "ShadowRoot");
        shadowRootCtor.SetPrototypeOf(dfCtor);
        shadowRootCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(shadowRootProto), writable: false, enumerable: false, configurable: false));
        shadowRootProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(shadowRootCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("ShadowRoot",
            PropertyDescriptor.Data(JsValue.Object(shadowRootCtor), writable: true, enumerable: false, configurable: true));

        // DocumentType inherits from Node.prototype.
        var dtProto = new JsObject(realm.NodePrototype!);
        realm.DocumentTypePrototype = dtProto;
        var dtCtor = new JsNativeFunction(realm, "DocumentType", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        dtCtor.SetPrototypeOf(realm.NodeConstructor!);
        dtCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(dtProto), writable: false, enumerable: false, configurable: false));
        dtProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(dtCtor), writable: true, enumerable: false, configurable: true));
        realm.DocumentTypeConstructor = dtCtor;
        realm.GlobalObject.DefineOwnProperty("DocumentType",
            PropertyDescriptor.Data(JsValue.Object(dtCtor), writable: true, enumerable: false, configurable: true));
    }

    /// <summary>Lookup a method on a parent prototype and call it bound to
    /// <paramref name="thisV"/>. Used when a subclass re-stamps a method that
    /// has the same body as its parent's (purely cosmetic).</summary>
    private static JsValue CallInherited(JsRealm realm, JsValue thisV, JsValue[] args,
        JsObject parentProto, string name)
    {
        var fn = parentProto.Get(name);
        return AbstractOperations.Call(realm.ActiveVm, fn, thisV, args);
    }

    /// <summary>Build a plain DOMRect-shaped JS object from a snapshot rect.
    /// Spec calls for a real <c>DOMRect</c> prototype; the bag here is
    /// duck-compatible for the read-only paths every test we care about
    /// touches (<c>r.width</c>, <c>r.top</c>, etc.).</summary>
    internal static JsObject BuildDomRect(JsRealm realm, LayoutRect rect)
    {
        var o = new JsObject(realm.ObjectPrototype);
        o.Set("x", JsValue.Number(rect.X));
        o.Set("y", JsValue.Number(rect.Y));
        o.Set("width", JsValue.Number(rect.Width));
        o.Set("height", JsValue.Number(rect.Height));
        o.Set("top", JsValue.Number(rect.Top));
        o.Set("right", JsValue.Number(rect.Right));
        o.Set("bottom", JsValue.Number(rect.Bottom));
        o.Set("left", JsValue.Number(rect.Left));
        // CSSOM View §6 — DOMRectReadOnly.toJSON() serializes the members.
        EventTargetBinding.DefineMethod(realm, o, "toJSON", (_, _) =>
        {
            var j = new JsObject(realm.ObjectPrototype);
            j.Set("x", JsValue.Number(rect.X));
            j.Set("y", JsValue.Number(rect.Y));
            j.Set("width", JsValue.Number(rect.Width));
            j.Set("height", JsValue.Number(rect.Height));
            j.Set("top", JsValue.Number(rect.Top));
            j.Set("right", JsValue.Number(rect.Right));
            j.Set("bottom", JsValue.Number(rect.Bottom));
            j.Set("left", JsValue.Number(rect.Left));
            return JsValue.Object(j);
        }, length: 0);
        return o;
    }

    /// <summary>A minimal CanvasRenderingContext2D supporting the text-metrics
    /// path (<c>font</c> + <c>measureText</c>) plus no-op drawing methods so
    /// code that grabs a 2d context doesn't crash. <c>measureText</c> width is
    /// an approximation: average glyph advance ≈ 0.5em of the font's px size,
    /// which is enough for column auto-sizing not to throw or collapse.</summary>
    internal static JsObject BuildCanvas2dContext(JsRealm realm)
    {
        var ctx = new JsObject(realm.ObjectPrototype);
        ctx.DefineOwnProperty("font",
            PropertyDescriptor.Data(JsValue.String("10px sans-serif"),
                writable: true, enumerable: true, configurable: true));

        EventTargetBinding.DefineMethod(realm, ctx, "measureText", (thisV, args) =>
        {
            var text = args.Length > 0 ? JsValue.ToStringValue(args[0]) : "";
            var metrics = new JsObject(realm.ObjectPrototype);
            metrics.Set("width", JsValue.Number(CanvasTextMetrics.MeasureWidth(text, thisV.IsObject && thisV.AsObject.Get("font") is { IsString: true } font ? font.AsString : null)));
            return JsValue.Object(metrics);
        }, length: 1);

        // No-op drawing surface: enough for feature-detection / incidental calls.
        foreach (var noop in new[]
        {
            "save", "restore", "beginPath", "closePath", "moveTo", "lineTo",
            "fill", "stroke", "fillRect", "clearRect", "strokeRect", "rect",
            "scale", "rotate", "translate", "setTransform", "fillText", "strokeText",
            "drawImage", "arc", "clip",
        })
        {
            EventTargetBinding.DefineMethod(realm, ctx, noop, (_, _) => JsValue.Undefined, length: 0);
        }

        return ctx;
    }

    /// <summary>Shared argument parsing for <c>scroll()</c>/<c>scrollTo()</c>/
    /// <c>scrollBy()</c> on elements and on the window. Accepts the
    /// <c>(x, y)</c> overload and the <c>ScrollToOptions</c> dictionary
    /// (<c>left</c>/<c>top</c>/<c>behavior</c>); <c>behavior</c> is accepted
    /// and ignored — "smooth" is treated as instant (v1 non-goal). Omitted
    /// members keep the current offset (absolute) or contribute a zero delta
    /// (relative). Non-finite values normalize to 0 per CSSOM.</summary>
    internal static void ParseScrollArgs(JsValue[] args, bool relative, double currentX, double currentY,
        out double x, out double y)
    {
        double? left = null, top = null;
        if (args.Length >= 2 && !args[0].IsObject)
        {
            left = JsValue.ToNumber(args[0]);
            top = JsValue.ToNumber(args[1]);
        }
        else if (args.Length >= 1 && args[0].IsObject)
        {
            var o = args[0].AsObject;
            var l = o.Get("left");
            if (!l.IsUndefined)
            {
                left = JsValue.ToNumber(l);
            }

            var t = o.Get("top");
            if (!t.IsUndefined)
            {
                top = JsValue.ToNumber(t);
            }
        }
        var lx = left.GetValueOrDefault();
        var ty = top.GetValueOrDefault();
        if (!double.IsFinite(lx))
        {
            lx = 0;
        }

        if (!double.IsFinite(ty))
        {
            ty = 0;
        }

        if (relative)
        {
            x = currentX + lx;
            y = currentY + ty;
        }
        else
        {
            x = left.HasValue ? lx : currentX;
            y = top.HasValue ? ty : currentY;
        }
    }

    /// <summary>CSSOM View §7 element scroll()/scrollTo()/scrollBy(). The
    /// root element scrolls the viewport; a non-scroller terminates without
    /// effect (the spec's "no associated scrolling box" step).</summary>
    internal static JsValue ScrollElementTo(JsRealm realm, Element e, JsValue[] args, bool relative)
    {
        var host = WindowBinding.LayoutHostForRealm(realm);
        if (host is null)
        {
            return JsValue.Undefined;
        }

        if (ElementScrolling.IsDocumentScroller(e))
        {
            var r = host.GetRootScrollMetrics();
            ParseScrollArgs(args, relative, r.ScrollLeft, r.ScrollTop, out var rx, out var ry);
            host.SetRootScrollOffset(rx, ry);
            return JsValue.Undefined;
        }
        if (!host.TryGetScrollMetrics(e, out var m))
        {
            return JsValue.Undefined;
        }

        ParseScrollArgs(args, relative, m.ScrollLeft, m.ScrollTop, out var x, out var y);
        host.SetScrollOffset(e, x, y);
        return JsValue.Undefined;
    }

    /// <summary>CSSOM View §7 dom-element-scrollintoview. Defaults are
    /// block:"start", inline:"nearest"; the boolean form maps true → block
    /// "start", false → block "end" (both inline "nearest"). behavior is
    /// accepted and treated as instant. Resolves the target rect, then walks
    /// each scrolling ancestor outward — innermost first, then the viewport —
    /// adjusting each offset just enough for the requested alignment.</summary>
    internal static JsValue ScrollIntoView(JsRealm realm, Element e, JsValue[] args)
    {
        var host = WindowBinding.LayoutHostForRealm(realm);
        if (host is null)
        {
            return JsValue.Undefined;
        }

        var blockAlign = ScrollAlign.Start;
        var inlineAlign = ScrollAlign.Nearest;
        if (args.Length > 0)
        {
            if (args[0].IsObject)
            {
                var o = args[0].AsObject;
                blockAlign = ParseScrollAlign(o.Get("block"), ScrollAlign.Start);
                inlineAlign = ParseScrollAlign(o.Get("inline"), ScrollAlign.Nearest);
            }
            else if (!JsValue.ToBoolean(args[0]))
            {
                blockAlign = ScrollAlign.End;
            }
        }

        ElementScrolling.IntoView(host, e, blockAlign, inlineAlign);
        return JsValue.Undefined;
    }

    private static ScrollAlign ParseScrollAlign(JsValue v, ScrollAlign fallback)
    {
        if (v.IsUndefined)
        {
            return fallback;
        }

        var s = JsValue.ToStringValue(v);
        // WebIDL would throw on an unknown enum value; the binding surface is
        // lenient and keeps the default instead.
        if (s.Equals("start", StringComparison.Ordinal))
        {
            return ScrollAlign.Start;
        }

        if (s.Equals("center", StringComparison.Ordinal))
        {
            return ScrollAlign.Center;
        }

        if (s.Equals("end", StringComparison.Ordinal))
        {
            return ScrollAlign.End;
        }

        if (s.Equals("nearest", StringComparison.Ordinal))
        {
            return ScrollAlign.Nearest;
        }

        return fallback;
    }

    /// <summary>If <paramref name="e"/> is a <c>&lt;script&gt;</c> or
    /// <c>&lt;iframe&gt;</c> and the mutated attribute is <c>src</c> with a
    /// non-empty value, notify the engine / iframe loader. For scripts this
    /// runs HTML §4.12.1 "prepare a script"; for iframes it triggers
    /// browsing-context load (WPT-07).</summary>
    private static void MaybeTriggerScriptSrc(JsRealm realm, Element e, string attrName)
    {
        if (!attrName.Equals("src", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var src = e.GetAttribute("src");
        if (string.IsNullOrWhiteSpace(src))
        {
            return;
        }

        if (e.LocalName.Equals("script", StringComparison.OrdinalIgnoreCase))
        {
            ScriptSrcHook.NotifySrcSet(realm, e);
        }
        else if (IFrameBinding.IsFrameElement(e))
        {
            IFrameBinding.OnSrcSet(realm, e);
        }
    }

    /// <summary>Build an inline-style CSSStyleDeclaration-shaped object for
    /// an element's style attribute. Property reads/writes parse/serialize
    /// the element's `style` attribute as a flat CSS property bag.
    /// Spec: CSSOM §6.1 CSSStyleDeclaration with cssText / getPropertyValue /
    /// setProperty / removeProperty plus camelCase shorthand accessors.</summary>
    internal static JsObject BuildInlineStyleDecl(JsRealm realm, Element element)
    {
        var obj = new JsObject(realm.ObjectPrototype);
        HtmlDomBindings.InstallCSSStyleProperties(realm, obj, element);
        foreach (var kebab in AllInlineStyleProperties)
        {
            var capturedKebab = kebab;
            var camel = KebabToCamel(kebab);
            // Kebab accessor
            EventTargetBinding.DefineAccessor(realm, obj, capturedKebab,
                (_, _) => JsValue.String(InlineStyleProperties.Get(element, capturedKebab)),
                (_, a) => { InlineStyleProperties.Set(element, capturedKebab, a.Length > 0 ? JsValue.ToStringValue(a[0]) : ""); return JsValue.Undefined; });
            // CamelCase accessor (only if different from kebab)
            if (camel != capturedKebab)
            {
                EventTargetBinding.DefineAccessor(realm, obj, camel,
                    (_, _) => JsValue.String(InlineStyleProperties.Get(element, capturedKebab)),
                    (_, a) => { InlineStyleProperties.Set(element, capturedKebab, a.Length > 0 ? JsValue.ToStringValue(a[0]) : ""); return JsValue.Undefined; });
            }
        }

        return obj;
    }

    /// <summary>CSS Typed OM 1 §6.3 — a mutable <c>StylePropertyMap</c> over the
    /// element's inline <c>style</c> attribute. <c>get</c>/<c>getAll</c> return
    /// CSSStyleValue objects (via <see cref="CssBinding"/>); <c>set</c>/<c>append</c>
    /// accept a CSSStyleValue or a string and serialize back into the attribute.</summary>
    internal static JsObject BuildInlineStyleMap(JsRealm realm, Element element)
    {
        var map = new JsObject(realm.ObjectPrototype);
        HtmlDomBindings.InstallStylePropertyMap(realm, map, element);
        InstallStyleMapForEach(realm, map, () => InlineStyleProperties.Entries(element));
        return map;
    }

    /// <summary>CSS Typed OM 1 §6.2 — a read-only <c>StylePropertyMapReadOnly</c>
    /// over the element's computed style, backed by the layout host. Enumeration
    /// spans the known property set, filtered to properties with a resolved value.</summary>
    internal static JsObject BuildComputedStyleMap(JsRealm realm, Element element)
    {
        var map = new JsObject(realm.ObjectPrototype);
        var properties = new ComputedStyleProperties(WindowBinding.LayoutHostForRealm(realm), element, InlineStylePropertyNames);
        HtmlDomBindings.InstallStylePropertyMapReadOnly(realm, map, properties);
        InstallStyleMapForEach(realm, map, properties.Entries);
        return map;
    }

    private static void InstallStyleMapForEach(JsRealm realm, JsObject map, Func<IEnumerable<(string Name, string Value)>> entries) =>
        EventTargetBinding.DefineMethod(realm, map, "forEach", (_, args) =>
        {
            if (args.Length == 0 || !AbstractOperations.IsCallable(args[0]))
            {
                return JsValue.Undefined;
            }

            foreach (var (prop, text) in entries())
            {
                AbstractOperations.Call(realm.ActiveVm, args[0], JsValue.Undefined,
                    new[] { JsValue.Object(CssBinding.WrapDeclaredValue(realm, prop, text)), JsValue.String(prop), JsValue.Object(map) });
            }
            return JsValue.Undefined;
        }, length: 1);

    /// <summary>Coerce a JS argument (CSSStyleValue object or string/number) to
    /// CSS text for writing into a declaration. Objects are serialized via their
    /// <c>toString</c> method (CSSStyleValue defines one); primitives use ToString.</summary>
    internal static string CoerceCssText(JsRealm realm, JsValue v)
    {
        if (v.IsObject)
        {
            var ts = v.AsObject.Get("toString");
            if (AbstractOperations.IsCallable(ts))
            {
                return JsValue.ToStringValue(AbstractOperations.Call(realm.ActiveVm, ts, v, Array.Empty<JsValue>())).Trim();
            }
        }
        return JsValue.ToStringValue(v).Trim();
    }

    private static string KebabToCamel(string kebab)
    {
        if (kebab.IndexOf('-') < 0)
        {
            return kebab;
        }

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

    /// <summary>The kebab-case CSS property names exposed as camelCase/kebab
    /// accessors on a CSSStyleDeclaration. Shared with <see cref="CssomBinding"/>.</summary>
    internal static IReadOnlyList<string> InlineStylePropertyNames => CoreInlineStyleNames;

    /// <summary>Public kebab→camel converter shared with <see cref="CssomBinding"/>.</summary>
    internal static string KebabToCamelPublic(string kebab) => KebabToCamel(kebab);

    // =====================================================================
    //                         Attr (WPT-05 DOM §4.9)
    // =====================================================================
    private static void InstallAttr(JsRealm realm)
    {
        // Attr.prototype inherits from Node.prototype (Attr is a Node subtype).
        var attrProto = new JsObject(realm.NodePrototype);
        realm.AttrPrototype = attrProto;

        EventTargetBinding.DefineAccessor(realm, attrProto, "namespaceURI",
            (thisV, _) => DomWrappers.UnwrapAttr(thisV) is { } a && a.Namespace is { } ns
                ? JsValue.String(ns) : JsValue.Null);

        // Attr constructor — illegal to call directly.
        var attrCtor = new JsNativeFunction(realm, "Attr", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        attrCtor.SetPrototypeOf(realm.NodeConstructor!);
        attrCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(attrProto), writable: false, enumerable: false, configurable: false));
        attrProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(attrCtor), writable: true, enumerable: false, configurable: true));
        realm.AttrConstructor = attrCtor;
        realm.GlobalObject.DefineOwnProperty("Attr",
            PropertyDescriptor.Data(JsValue.Object(attrCtor), writable: true, enumerable: false, configurable: true));
    }

    // Comprehensive list of CSS properties exposed via element.style.X
    private static readonly string[] CoreInlineStyleNames =
    [
        "display", "visibility", "opacity", "position", "top", "right", "bottom", "left",
        "z-index", "width", "height", "min-width", "min-height", "max-width", "max-height",
        "margin", "margin-top", "margin-right", "margin-bottom", "margin-left",
        "padding", "padding-top", "padding-right", "padding-bottom", "padding-left",
        "border", "border-width", "border-style", "border-color",
        "border-top", "border-right", "border-bottom", "border-left",
        "border-radius", "box-shadow", "outline",
        "background", "background-color", "background-image", "background-clip",
        "color", "font-size", "font-family", "font-weight", "font-style", "line-height",
        "text-align", "text-decoration", "text-transform", "white-space",
        "flex", "flex-direction", "flex-wrap", "justify-content", "align-items", "align-self",
        "gap", "row-gap", "column-gap",
        "overflow", "overflow-x", "overflow-y",
        "cursor", "pointer-events",
        "transform", "transition", "animation",
        "float", "clear",
        "filter", "backdrop-filter",
        "zoom",
        "content", "list-style", "list-style-type",
    ];

    // The seed list above plus every property the CSS engine knows, so
    // el.style.<anyProp> reflects per CSSOM §6.3 (camel-cased IDL attributes).
    private static readonly string[] AllInlineStyleProperties =
        CoreInlineStyleNames
            .Concat(Starling.Css.Properties.PropertyRegistry.All.Select(Starling.Css.Properties.PropertyRegistry.Name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    // =====================================================================
    //  CharacterData / Text / Comment / DocumentFragment interfaces
    //  DOM §4.10–4.11: expose constructors so `instanceof Text`,
    //  `instanceof Comment`, `instanceof DocumentFragment` work in JS.
    // =====================================================================
    private static void InstallCharacterDataInterfaces(JsRealm realm)
    {
        var nodeProto = realm.NodePrototype!;

        // CharacterData.prototype (§4.10) — inherits from Node.
        var cdProto = new JsObject(nodeProto);
        var cdCtor = MakeIllegalCtor(realm, "CharacterData");
        cdCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(cdProto), writable: false, enumerable: false, configurable: false));
        cdProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(cdCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("CharacterData",
            PropertyDescriptor.Data(JsValue.Object(cdCtor), writable: true, enumerable: false, configurable: true));

        // Text.prototype — inherits from CharacterData.
        var textProto = new JsObject(cdProto);
        var textCtor = MakeIllegalCtor(realm, "Text");
        textCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(textProto), writable: false, enumerable: false, configurable: false));
        textProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(textCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("Text",
            PropertyDescriptor.Data(JsValue.Object(textCtor), writable: true, enumerable: false, configurable: true));

        // Comment.prototype — inherits from CharacterData.
        var commentProto = new JsObject(cdProto);
        var commentCtor = MakeIllegalCtor(realm, "Comment");
        commentCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(commentProto), writable: false, enumerable: false, configurable: false));
        commentProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(commentCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("Comment",
            PropertyDescriptor.Data(JsValue.Object(commentCtor), writable: true, enumerable: false, configurable: true));

        // DocumentFragment.prototype — inherits from Node.
        var dfProto = new JsObject(nodeProto);
        var dfCtor = MakeIllegalCtor(realm, "DocumentFragment");
        dfCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(dfProto), writable: false, enumerable: false, configurable: false));
        dfProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(dfCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("DocumentFragment",
            PropertyDescriptor.Data(JsValue.Object(dfCtor), writable: true, enumerable: false, configurable: true));

        // ProcessingInstruction.prototype — inherits from CharacterData.
        var piProto = new JsObject(cdProto);
        var piCtor = MakeIllegalCtor(realm, "ProcessingInstruction");
        piCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(piProto), writable: false, enumerable: false, configurable: false));
        piProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(piCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("ProcessingInstruction",
            PropertyDescriptor.Data(JsValue.Object(piCtor), writable: true, enumerable: false, configurable: true));

        // CDATASection.prototype — inherits from Text.
        var cdataProto = new JsObject(textProto);
        var cdataCtor = MakeIllegalCtor(realm, "CDATASection");
        cdataCtor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(cdataProto), writable: false, enumerable: false, configurable: false));
        cdataProto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(cdataCtor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("CDATASection",
            PropertyDescriptor.Data(JsValue.Object(cdataCtor), writable: true, enumerable: false, configurable: true));

        // Register the prototypes so DomWrappers.WrapNode can use them.
        CharDataProtosPerRealm.Add(realm, new CharDataProtos(
            CharDataProto: cdProto,
            TextProto: textProto,
            CommentProto: commentProto,
            CDataProto: cdataProto,
            DocFragProto: dfProto,
            PIProto: piProto));
    }

    private static JsNativeFunction MakeIllegalCtor(JsRealm realm, string name) =>
        new JsNativeFunction(realm, name, 0,
            (_, _) => throw new JsThrow(realm.NewTypeError("Illegal constructor")),
            isConstructor: false);
}

internal sealed record CharDataProtos(
    JsObject CharDataProto,
    JsObject TextProto,
    JsObject CommentProto,
    JsObject CDataProto,
    JsObject DocFragProto,
    JsObject PIProto);
