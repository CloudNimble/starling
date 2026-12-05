// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cssom;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class HtmlDomBindings
{
    private static partial JsValue DocumentImplementation(JsRealm realm, Document self, JsObject wrapper)
    {
        var cached = wrapper.Get("__domImpl__");
        if (cached.IsUndefined)
        {
            var instance = new JsObject(realm.ObjectPrototype);
            InstallDOMImplementation(realm, instance, self.Implementation);
            EventTargetBinding.DefineMethod(realm, instance, "createDocumentFragment",
                (_, _) => IdlMarshal.Wrap(realm, new Document().CreateDocumentFragment()), length: 0);
            cached = JsValue.Object(instance);
            wrapper.Set("__domImpl__", cached);
        }

        return cached;
    }

    private static partial JsValue GetDocumentBody(JsRealm realm, Document self, JsObject wrapper) => IdlMarshal.Wrap(realm, self.HtmlBody);
    private static partial void SetDocumentBody(JsRealm realm, Document self, JsObject wrapper, JsValue value) =>
        self.HtmlBody = IdlMarshal.ToInterface<Element>(realm, value, "HTMLElement");

    private static partial JsValue NodeBaseURI(JsRealm realm, Node self, JsObject wrapper) =>
        JsValue.String((self as Document ?? self.OwnerDocument) is { } document ? NodeBindings.DocumentBaseUri(realm, document) : "");

    private static partial JsValue DocumentCreateElement(JsRealm realm, Document self, JsValue[] args)
    {
        var name = IdlMarshal.RequireString(realm, args, 0, "createElement", 1);
        try
        {
            var element = self.CreateNamedElement(name);
            return CustomElementsBinding.CreateDefinedElement(realm, self, element) ?? IdlMarshal.Wrap(realm, element);
        }
        catch (DomException ex)
        {
            throw IdlMarshal.Translate(IFrameBinding.RealmForDocument(realm, self) ?? realm, ex);
        }
    }

    private static partial JsValue DocumentCreateElementNS(JsRealm realm, Document self, JsValue[] args)
    {
        var ns = IdlMarshal.RequireNullableString(realm, args, 0, "createElementNS", 2);
        var name = IdlMarshal.RequireString(realm, args, 1, "createElementNS", 2);
        try
        {
            var element = self.CreateQualifiedElement(ns, name);
            return CustomElementsBinding.CreateDefinedElement(realm, self, element) ?? IdlMarshal.Wrap(realm, element);
        }
        catch (DomException ex)
        {
            throw IdlMarshal.Translate(IFrameBinding.RealmForDocument(realm, self) ?? realm, ex);
        }
    }

    private static partial JsValue DocumentCreateAttributeNS(JsRealm realm, Document self, JsObject wrapper, string? @namespace, string qualifiedName)
    {
        try
        {
            return IdlMarshal.Wrap(realm, self.CreateQualifiedAttribute(@namespace, qualifiedName));
        }
        catch (DomException ex)
        {
            throw IdlMarshal.Translate(IFrameBinding.RealmForDocument(realm, self) ?? realm, ex);
        }
    }

    private static partial JsValue DocumentImportNode(JsRealm realm, Document self, JsValue[] args) =>
        IdlMarshal.Wrap(realm, IdlMarshal.RequireInterface<Node>(realm, args, 0, "importNode", "Node", 1)
            .CloneNode(JsValue.ToBoolean(IdlMarshal.Argument(args, 1))));

    private static partial JsValue DocumentCreateEvent(JsRealm realm, Document self, JsObject wrapper, string @interface) =>
        EventTargetBinding.CreateLegacyEvent(realm, @interface);

    private static partial JsValue DocumentURL(JsRealm realm, Document self, JsObject wrapper) => JsValue.String(WindowBinding.UrlFor(realm, self));
    private static partial JsValue DocumentDocumentURI(JsRealm realm, Document self, JsObject wrapper) => DocumentURL(realm, self, wrapper);

    private static partial JsValue GetDocumentDomain(JsRealm realm, Document self, JsObject wrapper) =>
        JsValue.String(EffectiveDomain(realm, self) ?? "");

    // Accepts only the current domain. Moving to a parent domain needs the registrable domain
    // suffix check and an origin whose domain can change.
    private static partial void SetDocumentDomain(JsRealm realm, Document self, JsObject wrapper, JsValue value)
    {
        var given = IdlMarshal.ToUsvString(realm, value);
        if (EffectiveDomain(realm, self) is not { } domain || !given.Equals(domain, StringComparison.OrdinalIgnoreCase))
        {
            throw DomExceptionBinding.Throw(IFrameBinding.RealmForDocument(realm, self) ?? realm, "SecurityError",
                $"Failed to set document.domain to '{given}': it is not the domain of this document.");
        }
    }

    private static string? EffectiveDomain(JsRealm realm, Document self) =>
        WindowBinding.DocumentHasBrowsingContext(realm, self) ? DocumentAddress.For(self)?.EffectiveDomain : null;

    // No navigation records a referrer, and requests send no Referer header.
    private static partial JsValue DocumentReferrer(JsRealm realm, Document self, JsObject wrapper) => JsValue.String("");

    private static partial JsValue DocumentScrollingElement(JsRealm realm, Document self, JsObject wrapper) =>
        IdlMarshal.Wrap(realm, CssomViewQueries.ScrollingElement(LayoutHostFor(realm, self), self));

    private static partial JsValue DocumentElementsFromPoint(JsRealm realm, Document self, JsObject wrapper, double x, double y) =>
        NodeBindings.MakeArray(realm, [.. CssomViewQueries.ElementsFromPoint(LayoutHostFor(realm, self), self, x, y).Select(e => JsValue.Object(DomWrappers.Wrap(realm, e)))]);

    private static partial JsValue DocumentElementFromPoint(JsRealm realm, Document self, JsObject wrapper, double x, double y) =>
        IdlMarshal.Wrap(realm, CssomViewQueries.ElementFromPoint(LayoutHostFor(realm, self), self, x, y));

    private static partial JsValue ElementCheckVisibility(JsRealm realm, Element self, JsObject wrapper, CheckVisibilityOptions options) =>
        JsValue.Boolean(CssomViewQueries.CheckVisibility(LayoutHostFor(realm, self.OwnerDocument), self, options));

    // The layout host lays out the realm's own document; any other document has no viewport.
    private static ILayoutHost? LayoutHostFor(JsRealm realm, Document? document) =>
        ReferenceEquals(document, WindowBinding.AssociatedDocument(realm)) ? WindowBinding.LayoutHostForRealm(realm) : null;

    private static partial JsValue DocumentLocation(JsRealm realm, Document self, JsObject wrapper) =>
        WindowBinding.DocumentHasBrowsingContext(realm, self) ? JsValue.Object(WindowBinding.LocationObjectFor(realm, self)) : JsValue.Null;

    private static partial JsValue DocumentDefaultView(JsRealm realm, Document self, JsObject wrapper) =>
        ReferenceEquals(DomWrappers.UnwrapDocument(realm.GlobalObject.Get("document")), self) ? JsValue.Object(realm.GlobalObject)
            : IFrameBinding.WindowForDocument(realm, self) is { } window ? JsValue.Object(window) : JsValue.Null;

    private static partial JsValue DocumentStyleSheets(JsRealm realm, Document self, JsObject wrapper) => CssomBinding.StyleSheetsAccessor(realm, JsValue.Object(wrapper));
    private static partial JsValue DocumentGetAnimations(JsRealm realm, Document self, JsObject wrapper) => WebAnimationsBinding.GetAnimations(realm, null);
    private static partial JsValue DocumentGetElementsByName(JsRealm realm, Document self, JsObject wrapper, string elementName) =>
        NodeBindings.BuildNodeList(realm, () => self.GetElementsByName(elementName).ToList<Node>());

    private static partial JsValue HTMLIFrameElementContentDocument(JsRealm realm, Element self, JsObject wrapper) =>
        IFrameBinding.IsFrameElement(self) ? IdlMarshal.Wrap(realm, IFrameBinding.EnsureContext(self).Document) : JsValue.Null;

    private static partial JsValue HTMLIFrameElementContentWindow(JsRealm realm, Element self, JsObject wrapper) =>
        IFrameBinding.IsFrameElement(self) ? JsValue.Object(IFrameBinding.EnsureContentWindow(realm, IFrameBinding.EnsureContext(self))) : JsValue.Null;

    private static partial JsValue HTMLElementFocus(JsRealm realm, Element self, JsValue[] args)
    {
        self.Focus();
        return JsValue.Undefined;
    }

    private static partial JsValue SVGElementFocus(JsRealm realm, Starling.Dom.Svg.SvgElement self, JsValue[] args) => HTMLElementFocus(realm, self, args);
    private static partial JsValue MathMLElementFocus(JsRealm realm, Element self, JsValue[] args) => HTMLElementFocus(realm, self, args);

    private static partial JsValue GetHTMLElementInnerText(JsRealm realm, Element self, JsObject wrapper) =>
        JsValue.String(RenderedText.Get(LayoutHostFor(realm, self.OwnerDocument), self));

    private static partial void SetHTMLElementInnerText(JsRealm realm, Element self, JsObject wrapper, JsValue value) =>
        self.SetInnerText(LegacyNullToEmptyString(realm, value));

    private static partial JsValue GetHTMLElementOuterText(JsRealm realm, Element self, JsObject wrapper) =>
        GetHTMLElementInnerText(realm, self, wrapper);

    private static partial void SetHTMLElementOuterText(JsRealm realm, Element self, JsObject wrapper, JsValue value) =>
        self.SetOuterText(LegacyNullToEmptyString(realm, value));

    private static string LegacyNullToEmptyString(JsRealm realm, JsValue value) => value.IsNull ? "" : IdlMarshal.ToDomString(realm, value);

    private static partial JsValue HTMLElementDataset(JsRealm realm, Element self, JsObject wrapper) => IdlInterfaces.Wrap(realm, DomStringMap.For(self));
    private static partial JsValue SVGElementDataset(JsRealm realm, Starling.Dom.Svg.SvgElement self, JsObject wrapper) => HTMLElementDataset(realm, self, wrapper);
    private static partial JsValue MathMLElementDataset(JsRealm realm, Element self, JsObject wrapper) => HTMLElementDataset(realm, self, wrapper);
    private static partial JsValue SVGElementStyle(JsRealm realm, Starling.Dom.Svg.SvgElement self, JsObject wrapper) => HTMLElementStyle(realm, self, wrapper);
    private static partial JsValue MathMLElementStyle(JsRealm realm, Element self, JsObject wrapper) => HTMLElementStyle(realm, self, wrapper);

    private static partial JsValue HTMLElementStyle(JsRealm realm, Element self, JsObject wrapper)
    {
        var value = wrapper.Get("__style__");
        if (value.IsUndefined)
        {
            value = JsValue.Object(NodeBindings.BuildInlineStyleDecl(realm, self));
            wrapper.Set("__style__", value);
        }

        return value;
    }

    private static partial JsValue HTMLStyleElementSheet(JsRealm realm, Element self, JsObject wrapper) => CssomBinding.StyleElementSheetAccessor(realm, JsValue.Object(wrapper));
    private static partial JsValue HTMLLinkElementSheet(JsRealm realm, Element self, JsObject wrapper) => CssomBinding.StyleElementSheetAccessor(realm, JsValue.Object(wrapper));
    private static partial JsValue HTMLElementAttributeStyleMap(JsRealm realm, Element self, JsObject wrapper) => JsValue.Object(NodeBindings.BuildInlineStyleMap(realm, self));
    private static partial JsValue ElementComputedStyleMap(JsRealm realm, Element self, JsObject wrapper) => JsValue.Object(NodeBindings.BuildComputedStyleMap(realm, self));
    private static partial JsValue ElementAnimate(JsRealm realm, Element self, JsValue[] args) => WebAnimationsBinding.Animate(realm, self, args);
    private static partial JsValue ElementGetAnimations(JsRealm realm, Element self, JsValue[] args) => WebAnimationsBinding.GetAnimations(realm, self);

    private static partial JsValue StylePropertyMapGet(JsRealm realm, Element self, JsObject wrapper, string property)
    {
        var name = InlineStyleProperties.NormalizeName(property);
        return WrapStyleValue(realm, name, InlineStyleProperties.Get(self, name));
    }

    private static partial JsValue StylePropertyMapReadOnlyGet(JsRealm realm, ComputedStyleProperties self, JsObject wrapper, string property)
    {
        var name = InlineStyleProperties.NormalizeName(property);
        return WrapStyleValue(realm, name, self.GetPropertyValue(name));
    }

    private static JsValue WrapStyleValue(JsRealm realm, string property, string text) => text.Length == 0 ? JsValue.Undefined : JsValue.Object(CssBinding.WrapDeclaredValue(realm, property, text));

    private static partial JsValue StylePropertyMapGetAll(JsRealm realm, Element self, JsObject wrapper, string property) =>
        StyleValueArray(realm, StylePropertyMapGet(realm, self, wrapper, property));

    private static partial JsValue StylePropertyMapReadOnlyGetAll(JsRealm realm, ComputedStyleProperties self, JsObject wrapper, string property) =>
        StyleValueArray(realm, StylePropertyMapReadOnlyGet(realm, self, wrapper, property));

    private static JsValue StyleValueArray(JsRealm realm, JsValue value) => NodeBindings.MakeArray(realm, value.IsUndefined ? [] : [value]);

    private static partial JsValue StylePropertyMapSet(JsRealm realm, Element self, JsObject wrapper, JsValue[] args)
    {
        if (args.Length >= 2)
        {
            InlineStyleProperties.Set(self, IdlMarshal.ToUsvString(realm, args[0]), NodeBindings.CoerceCssText(realm, args[1]));
        }

        return JsValue.Undefined;
    }

    private static partial JsValue StylePropertyMapAppend(JsRealm realm, Element self, JsObject wrapper, JsValue[] args)
    {
        if (args.Length >= 2)
        {
            var name = InlineStyleProperties.NormalizeName(IdlMarshal.ToUsvString(realm, args[0]));
            self.AppendStyleProperty(name, NodeBindings.CoerceCssText(realm, args[1]));
        }

        return JsValue.Undefined;
    }

    private static partial JsValue HTMLCanvasElementGetContext(JsRealm realm, Element self, JsObject wrapper, string contextId, JsValue options) =>
        self.LocalName.Equals("canvas", StringComparison.OrdinalIgnoreCase) && contextId == "2d" ? JsValue.Object(NodeBindings.BuildCanvas2dContext(realm)) : JsValue.Null;

    private static OffsetMetrics Offsets(JsRealm realm, Element self) =>
        WindowBinding.LayoutHostForRealm(realm)?.TryGetOffsetMetrics(self, out var offsets) == true ? offsets : default;

    private static partial JsValue HTMLElementOffsetParent(JsRealm realm, Element self, JsObject wrapper) => IdlMarshal.Wrap(realm, Offsets(realm, self).OffsetParent);
    private static partial JsValue HTMLElementOffsetLeft(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(Offsets(realm, self).OffsetLeft);
    private static partial JsValue HTMLElementOffsetTop(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(Offsets(realm, self).OffsetTop);
    private static partial JsValue HTMLElementOffsetWidth(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(Offsets(realm, self).OffsetWidth);
    private static partial JsValue HTMLElementOffsetHeight(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(Offsets(realm, self).OffsetHeight);
    private static partial JsValue ElementClientTop(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(ClientEdge(realm, self, "top"));
    private static partial JsValue ElementClientLeft(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(ClientEdge(realm, self, "left"));

    // CSSOM View §7 clientTop and clientLeft: zero without a box or for an
    // inline box, else the border width. Scrollbars overlay the padding box,
    // so none sits between the border and padding edges.
    private static int ClientEdge(JsRealm realm, Element self, string side)
    {
        if (WindowBinding.LayoutHostForRealm(realm) is not { } host
            || !host.TryGetBoxSizes(self, out _)
            || host.GetComputedProperty(self, "display") == "inline")
        {
            return 0;
        }

        // CSS Backgrounds §3.3: the computed width is zero when the style is
        // none or hidden. The resolved width the host reports ignores that.
        if (host.GetComputedProperty(self, $"border-{side}-style") is "none" or "hidden")
        {
            return 0;
        }

        var width = host.GetComputedProperty(self, $"border-{side}-width");
        return width.EndsWith("px", StringComparison.Ordinal)
            && double.TryParse(width.AsSpan(0, width.Length - 2), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var px)
            && double.IsFinite(px)
            ? (int)Math.Truncate(px)
            : 0;
    }

    private static partial JsValue ElementClientWidth(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(Offsets(realm, self).ClientWidth);
    private static partial JsValue ElementClientHeight(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(Offsets(realm, self).ClientHeight);

    private static partial JsValue ElementGetBoundingClientRect(JsRealm realm, Element self, JsObject wrapper) =>
        GeometryBindings.WrapRect(realm, WindowBinding.LayoutHostForRealm(realm)?.TryGetBoundingClientRect(self, out var rect) == true ? rect : default);
    private static partial JsValue ElementGetClientRects(JsRealm realm, Element self, JsObject wrapper) =>
        GeometryBindings.WrapRectList(realm, WindowBinding.LayoutHostForRealm(realm)?.TryGetBoundingClientRect(self, out var rect) == true ? [rect] : []);

    private static partial JsValue ElementScrollWidth(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(ElementScrolling.Size(WindowBinding.LayoutHostForRealm(realm), self, false));
    private static partial JsValue ElementScrollHeight(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(ElementScrolling.Size(WindowBinding.LayoutHostForRealm(realm), self, true));
    private static partial JsValue GetElementScrollLeft(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(ElementScrolling.ReadOffset(WindowBinding.LayoutHostForRealm(realm), self, false));
    private static partial JsValue GetElementScrollTop(JsRealm realm, Element self, JsObject wrapper) => JsValue.Number(ElementScrolling.ReadOffset(WindowBinding.LayoutHostForRealm(realm), self, true));
    private static partial void SetElementScrollLeft(JsRealm realm, Element self, JsObject wrapper, JsValue value) => ElementScrolling.WriteOffset(WindowBinding.LayoutHostForRealm(realm), self, false, JsValue.ToNumber(value));
    private static partial void SetElementScrollTop(JsRealm realm, Element self, JsObject wrapper, JsValue value) => ElementScrolling.WriteOffset(WindowBinding.LayoutHostForRealm(realm), self, true, JsValue.ToNumber(value));

    private static partial JsValue ElementScroll(JsRealm realm, Element self, JsValue[] args) => NodeBindings.ScrollElementTo(realm, self, args, false);
    private static partial JsValue ElementScrollTo(JsRealm realm, Element self, JsValue[] args) => NodeBindings.ScrollElementTo(realm, self, args, false);
    private static partial JsValue ElementScrollBy(JsRealm realm, Element self, JsValue[] args) => NodeBindings.ScrollElementTo(realm, self, args, true);
    private static partial JsValue ElementScrollIntoView(JsRealm realm, Element self, JsValue[] args) => NodeBindings.ScrollIntoView(realm, self, args);

    private static partial JsValue DocumentAll(JsRealm realm, Document self, JsObject wrapper) => IdlInterfaces.Wrap(realm, self.All);

    // HTML §16.3.4: clear(), captureEvents() and releaseEvents() must do nothing.
    private static partial JsValue DocumentClear(JsRealm realm, Document self, JsObject wrapper) => JsValue.Undefined;
    private static partial JsValue DocumentCaptureEvents(JsRealm realm, Document self, JsObject wrapper) => JsValue.Undefined;
    private static partial JsValue DocumentReleaseEvents(JsRealm realm, Document self, JsObject wrapper) => JsValue.Undefined;

    // execCommand §"Methods to query and execute commands": Starling has no
    // editing, and a command that does nothing must not be supported. Each
    // method then answers as for an unsupported command.
    private static partial JsValue DocumentExecCommand(JsRealm realm, Document self, JsObject wrapper, string commandId, bool showUI, string value) => JsValue.False;
    private static partial JsValue DocumentQueryCommandEnabled(JsRealm realm, Document self, JsObject wrapper, string commandId) => JsValue.False;
    private static partial JsValue DocumentQueryCommandIndeterm(JsRealm realm, Document self, JsObject wrapper, string commandId) => JsValue.False;
    private static partial JsValue DocumentQueryCommandState(JsRealm realm, Document self, JsObject wrapper, string commandId) => JsValue.False;
    private static partial JsValue DocumentQueryCommandSupported(JsRealm realm, Document self, JsObject wrapper, string commandId) => JsValue.False;
    private static partial JsValue DocumentQueryCommandValue(JsRealm realm, Document self, JsObject wrapper, string commandId) => JsValue.String(string.Empty);
}
