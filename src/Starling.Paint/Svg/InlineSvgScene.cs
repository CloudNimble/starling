// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using SixLabors.ImageSharp;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using Starling.Common.Image;
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Transforms;
using Starling.Css.Values;
using Starling.Dom;

namespace Starling.Paint.Svg;

/// <summary>
/// The inline <c>&lt;svg&gt;</c> elements of one document as a retained SVG
/// tree the <see cref="SvgImageDecoder"/> renders. Each element keeps one
/// tree node, updated in place from its attributes and computed style, so a
/// change rewrites only the nodes it reaches and nothing is parsed again.
/// <c>url(#id)</c> and <c>href</c> resolve across every svg of the document.
/// </summary>
public sealed class InlineSvgScene
{
    private static readonly ConditionalWeakTable<Document, InlineSvgScene> s_documents = new();
    private static readonly SvgStyleSheet s_noSheet = new();

    // Every property the decoder reads. The decoder sees neither document
    // style sheets nor var(), so each node carries the computed value in its
    // style attribute, which the decoder applies last.
    private static readonly PropertyId[] s_penProperties =
    [
        PropertyId.StrokeDasharray, PropertyId.StrokeDashoffset, PropertyId.StrokeLinecap, PropertyId.StrokeLinejoin,
        PropertyId.StrokeMiterlimit,
    ];

    private static readonly (PropertyId Id, string Name)[] s_paintProperties =
    [
        (PropertyId.Fill, "fill"),
        (PropertyId.FillOpacity, "fill-opacity"),
        (PropertyId.FillRule, "fill-rule"),
        (PropertyId.Stroke, "stroke"),
        (PropertyId.StrokeWidth, "stroke-width"),
        (PropertyId.StrokeOpacity, "stroke-opacity"),
        (PropertyId.StrokeDasharray, "stroke-dasharray"),
        (PropertyId.StrokeDashoffset, "stroke-dashoffset"),
        (PropertyId.StrokeLinecap, "stroke-linecap"),
        (PropertyId.StrokeLinejoin, "stroke-linejoin"),
        (PropertyId.StrokeMiterlimit, "stroke-miterlimit"),
        (PropertyId.PaintOrder, "paint-order"),
        (PropertyId.VectorEffect, "vector-effect"),
        (PropertyId.MarkerStart, "marker-start"),
        (PropertyId.MarkerMid, "marker-mid"),
        (PropertyId.MarkerEnd, "marker-end"),
        (PropertyId.ClipRule, "clip-rule"),
        (PropertyId.ClipPath, "clip-path"),
        (PropertyId.MaskImage, "mask"),
        (PropertyId.Filter, "filter"),
        (PropertyId.StopColor, "stop-color"),
        (PropertyId.StopOpacity, "stop-opacity"),
        (PropertyId.FloodColor, "flood-color"),
        (PropertyId.FloodOpacity, "flood-opacity"),
        (PropertyId.Opacity, "opacity"),
        (PropertyId.MixBlendMode, "mix-blend-mode"),
        (PropertyId.Visibility, "visibility"),
        (PropertyId.Display, "display"),
        (PropertyId.FontFamily, "font-family"),
        (PropertyId.FontSize, "font-size"),
    ];

    private readonly Document _document;
    private readonly ConditionalWeakTable<Element, Node> _nodes = [];
    private readonly ConditionalWeakTable<Text, XText> _texts = [];
    private readonly ConditionalWeakTable<Element, SvgImage> _images = [];

    // The svgs a reference reached that no layout syncs, such as a zero-size
    // or display: none svg of shared defs. Each sync brings them up to date.
    private readonly HashSet<Element> _unlaidRoots = [];

    // Styles resource lookups of svgs not yet in the tree; the last sync's.
    private Func<Element, ComputedStyle>? _styleOf;

    // Advances on every change, so an image that reached into another svg
    // knows to draw again.
    private int _version;

    private InlineSvgScene(Document document)
    {
        _document = document;
    }

    /// <summary>The scene of <paramref name="document"/>.</summary>
    public static InlineSvgScene For(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return s_documents.GetValue(document, static d => new InlineSvgScene(d));
    }

    /// <summary>
    /// Brings the tree of <paramref name="svg"/> up to date with the DOM and
    /// <paramref name="styleOf"/>, and returns its image. The image is the
    /// same object across calls; it draws again after a change.
    /// <paramref name="budget"/> charges the image's rasters when the image
    /// is first made.
    /// </summary>
    public SvgImage Sync(Element svg, Func<Element, ComputedStyle> styleOf, PixelBudget? budget)
    {
        ArgumentNullException.ThrowIfNull(svg);
        ArgumentNullException.ThrowIfNull(styleOf);
        Node node;
        _styleOf = styleOf;
        _unlaidRoots.Remove(svg);
        foreach (var root in _unlaidRoots)
        {
            if (root.IsConnected && !_images.TryGetValue(root, out _) && SyncElement(root, styleOf, parentStyle: null, out _))
            {
                _version++;
            }
        }

        _images.TryGetValue(svg, out var existing);
        var change = _change = new Change(existing);
        bool changed;
        try
        {
            changed = SyncElement(svg, styleOf, parentStyle: null, out var synced);
            node = synced;
        }
        finally
        {
            _change = null;
        }

        if (changed)
        {
            _version++;
        }

        var color = node.Style.GetColor(PropertyId.Color);
        if (!_images.TryGetValue(svg, out var image))
        {
            var ids = new Ids(this, node.Xml, paintServersOnly: false);
            var servers = new Ids(this, node.Xml, paintServersOnly: true);
            image = SvgImage.FromTree(node.Xml, new SvgImageDecoder.PreparedDocument(s_noSheet, servers, ids), color, budget, _version);
            ids.Owner = image;
            servers.Owner = image;
            _images.AddOrUpdate(svg, image);
        }
        else if (changed)
        {
            // A resource in another svg may have changed too, and a region redraw would miss it.
            image.Refresh(color, _version, image.ReachesOtherSvgs ? null : change.Region());
        }
        else if ((image.ReachesOtherSvgs && image.SceneVersion != _version) || !Equals(image.CurrentColor, color))
        {
            image.Refresh(color, _version, changed: null);
        }

        return image;
    }

    /// <summary>The style an element had at its last sync, or null when no
    /// sync has reached it.</summary>
    public ComputedStyle? LastStyle(Element element)
        => _nodes.TryGetValue(element, out var node) ? node.Style : null;

    /// <summary>
    /// The element of the inline <paramref name="svg"/> under the point
    /// <paramref name="x"/>, <paramref name="y"/> of its content box, which is
    /// <paramref name="width"/> x <paramref name="height"/> CSS px, by each
    /// shape's <c>pointer-events</c>, fill rule, stroke, transforms and clips.
    /// A hit inside a <c>&lt;use&gt;</c> instance is the <c>use</c> element.
    /// Null when no shape is hit or no sync has reached the svg.
    /// </summary>
    public Element? HitTest(Element svg, double x, double y, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(svg);
        if (!_images.TryGetValue(svg, out var image) || !(width > 0) || !(height > 0))
        {
            return null;
        }

        var node = SvgImageDecoder.HitTest(image, (float)width, (float)height, new Vector2((float)x, (float)y), HitStyle);
        return node is null ? null : ElementOf(node);
    }

    /// <summary>Every element <see cref="HitTest"/> could return at the
    /// point, topmost first.</summary>
    public IReadOnlyList<Element> HitTestAll(Element svg, double x, double y, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(svg);
        if (!_images.TryGetValue(svg, out var image) || !(width > 0) || !(height > 0))
        {
            return [];
        }

        var hits = new List<Element>();
        foreach (var node in SvgImageDecoder.HitTestAll(image, (float)width, (float)height, new Vector2((float)x, (float)y), HitStyle))
        {
            if (ElementOf(node) is { } element)
            {
                hits.Add(element);
            }
        }

        return hits;
    }

    /// <summary>
    /// The geometry of <paramref name="element"/>, a descendant of an inline
    /// svg whose content box is <paramref name="width"/> x
    /// <paramref name="height"/> CSS px. Null when no sync has reached it or
    /// <c>display: none</c> hides it.
    /// </summary>
    public SvgElementGeometry? Geometry(Element element, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (OutermostSvg(element) is not { } svg
            || !_images.TryGetValue(svg, out var image)
            || !_nodes.TryGetValue(element, out var node)
            || !Rendered(node.Xml)
            || SvgImageDecoder.UserToViewport(image, node.Xml, (float)width, (float)height) is not { } toViewport)
        {
            return null;
        }

        var box = SvgImageDecoder.BoundingBox(image, node.Xml, (float)width, (float)height) ?? default;
        var path = SvgImageDecoder.ShapePath(image, node.Xml, (float)width, (float)height);
        var style = HitStyle(node.Xml);
        return new SvgElementGeometry(svg, new Layout.Rect(box.X, box.Y, box.Width, box.Height), toViewport,
            ToNearestViewport(image, node.Xml, toViewport, (float)width, (float)height), path,
            style?.EvenOdd == true, style?.StrokeWidth ?? 1f);
    }

    // [Spec] SVG 2 §4.4.2 getCTM: the matrix ends in the space of the
    // closest ancestor viewport element, including that ancestor's own
    // transform, so its placement in its parent counts too.
    private static Matrix3x2 ToNearestViewport(SvgImage image, XElement xml, Matrix3x2 toViewport, float width, float height)
    {
        var viewport = xml.Parent;
        while (viewport is not null && !viewport.Name.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
        {
            viewport = viewport.Parent;
        }

        if (viewport?.Parent is not { } placedIn
            || SvgImageDecoder.UserToViewport(image, placedIn, width, height) is not { } outer
            || !Matrix3x2.Invert(outer, out var inverse))
        {
            return toViewport;
        }

        return toViewport * inverse;
    }

    /// <summary>The outermost svg element at or above <paramref name="element"/>, or null outside svg.</summary>
    public static Element? OutermostSvg(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        Element? svg = null;
        for (Element? current = element; current is { Namespace: Dom.Svg.SvgElement.SvgNamespace }; current = current.ParentElement)
        {
            if (current.LocalName == "svg")
            {
                svg = current;
            }
        }

        return svg;
    }

    // How far the painted stroke reaches past the outline, in user units: a
    // miter join reaches miterlimit half stroke widths, and squares and
    // round caps and joins reach less.
    private static float StrokeReachOf(ComputedStyle style)
    {
        var miter = style.Get(PropertyId.StrokeMiterlimit) is CssNumber number ? (float)number.Value : 4f;
        return MathF.Max(4f, miter) * StrokeWidthOf(style) / 2f + 1f;
    }

    // In user units; a percentage counts as 1.
    private static float StrokeWidthOf(ComputedStyle style) => style.Get(PropertyId.StrokeWidth) switch
    {
        CssLength { Unit: CssLengthUnit.Px } length => (float)length.Value,
        CssNumber number => (float)number.Value,
        _ => 1f,
    };

    private bool Rendered(XElement node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (HitStyle(current) is not { Displayed: true })
            {
                return false;
            }
        }

        return true;
    }

    private SvgHitStyle? HitStyle(XElement node)
    {
        if (ElementOf(node) is not { } element || !_nodes.TryGetValue(element, out var known))
        {
            return null;
        }

        var style = known.Style;
        var pointerEvents = style.Get(PropertyId.PointerEvents) is CssKeyword { Name: var keyword }
            ? keyword.ToLowerInvariant() switch
            {
                "visiblefill" => SvgPointerEvents.VisibleFill,
                "visiblestroke" => SvgPointerEvents.VisibleStroke,
                "visible" => SvgPointerEvents.Visible,
                "painted" => SvgPointerEvents.Painted,
                "fill" => SvgPointerEvents.Fill,
                "stroke" => SvgPointerEvents.Stroke,
                "all" => SvgPointerEvents.All,
                "bounding-box" => SvgPointerEvents.BoundingBox,
                "none" => SvgPointerEvents.None,
                _ => SvgPointerEvents.VisiblePainted,
            }
            : SvgPointerEvents.VisiblePainted;
        return new SvgHitStyle(
            Displayed: !IsKeyword(style.Get(PropertyId.Display), "none"),
            Visible: IsKeyword(style.Get(PropertyId.Visibility), "visible"),
            PointerEvents: pointerEvents,
            HasFill: !IsKeyword(style.Get(PropertyId.Fill), "none"),
            HasStroke: !IsKeyword(style.Get(PropertyId.Stroke), "none"),
            StrokeWidth: StrokeWidthOf(style),
            EvenOdd: IsKeyword(style.Get(PropertyId.FillRule), "evenodd"),
            Pen: PenOf(style));
    }

    private static SvgStyle PenOf(ComputedStyle style)
    {
        var pen = new SvgStyle();
        var text = new StringBuilder();
        foreach (var id in s_penProperties)
        {
            Append(text, PropertyRegistry.Name(id), ValueText(id, style.Get(id), style));
        }

        pen.ApplyStyleString(text.ToString());
        pen.StrokeWidth = StrokeWidthOf(style);
        return pen;
    }

    /// <summary>The tree node of <paramref name="element"/>, or null when no sync has reached it.</summary>
    internal XElement? NodeOf(Element element)
        => _nodes.TryGetValue(element, out var node) ? node.Xml : null;

    /// <summary>The DOM element a tree node stands for.</summary>
    internal static Element? ElementOf(XElement node) => node.Annotation<Element>();

    // The tree node of the element with this id anywhere in the document,
    // brought into the tree first when its svg has not been synced.
    private XElement? Resolve(string id)
    {
        if (_document.GetElementById(id) is not { } element)
        {
            return null;
        }

        if (_nodes.TryGetValue(element, out var known))
        {
            return known.Xml;
        }

        if (_styleOf is not { } styleOf)
        {
            return null;
        }

        var root = element;
        while (root.ParentElement is { Namespace: Dom.Svg.SvgElement.SvgNamespace } parent)
        {
            root = parent;
        }

        SyncElement(root, styleOf, parentStyle: null, out _);
        _unlaidRoots.Add(root);
        return _nodes.TryGetValue(element, out var synced) ? synced.Xml : null;
    }

    private bool SyncElement(Element element, Func<Element, ComputedStyle> styleOf, ComputedStyle? parentStyle, out Node node)
    {
        var style = styleOf(element);
        if (!_nodes.TryGetValue(element, out var existing))
        {
            var xml = new XElement(element.LocalName);
            xml.AddAnnotation(element);
            existing = new Node(xml, style);
            _nodes.AddOrUpdate(element, existing);
            _change?.Full();
        }

        node = existing;
        var before = node.Style;
        node.Style = style;
        // With no DOM change since the last sync, the attributes and child
        // list still match, and the styles decide whether anything else did.
        var domVersion = element.OwnerDocument?.MutationVersion ?? -1;
        if (node.DomVersion != domVersion)
        {
            node.Reference = (element.GetAttribute("href") ?? element.GetAttributeNS("http://www.w3.org/1999/xlink", "href")) is ['#', .. var id]
                ? id
                : null;
        }

        if (node.Reference is { } target)
        {
            _change?.Referenced.Add(target);
        }

        if (node.DomVersion == domVersion && ReferenceEquals(before, style) && ReferenceEquals(node.ParentStyle, parentStyle))
        {
            var childChanged = false;
            foreach (var childXml in node.Xml.Elements())
            {
                if (childXml.Annotation<Element>() is { } childElement)
                {
                    childChanged |= SyncElement(childElement, styleOf, style, out _);
                }
            }

            return childChanged;
        }

        node.DomVersion = domVersion;
        node.ParentStyle = parentStyle;
        var changed = SyncAttributes(element, node.Xml, Declarations(element, style, parentStyle), before);
        if (changed)
        {
            ForgetBounds(node.Xml);
        }

        var children = new List<XNode>();
        for (var child = element.FirstChild; child is not null; child = child.NextSibling)
        {
            switch (child)
            {
                // The document cascade already applied it.
                case Element { LocalName: "style" }:
                    break;
                case Element childElement:
                    changed |= SyncElement(childElement, styleOf, style, out var childNode);
                    children.Add(childNode.Xml);
                    break;
                case Text text:
                    var xmlText = _texts.GetValue(text, static t => new XText(t.Data));
                    if (xmlText.Value != text.Data)
                    {
                        xmlText.Value = text.Data;
                        _change?.Full();
                        changed = true;
                    }

                    children.Add(xmlText);
                    break;
            }
        }

        if (!SameNodes(node.Xml, children))
        {
            node.Xml.RemoveNodes();
            foreach (var child in children)
            {
                // A node moved from another parent leaves it first, or Add would copy it.
                if (child.Parent is not null)
                {
                    child.Remove();
                }

                node.Xml.Add(child);
            }

            ForgetBounds(node.Xml);
            _change?.Full();
            changed = true;
        }

        return changed;
    }

    // A node's attributes place its whole subtree, so its descendants'
    // retained bounds go with its own.
    private static void ForgetBounds(XElement xml)
    {
        foreach (var element in xml.DescendantsAndSelf())
        {
            element.RemoveAnnotations<SvgImageDecoder.RetainedBounds>();
        }
    }

    private static bool SameNodes(XElement parent, List<XNode> children)
    {
        var i = 0;
        foreach (var existing in parent.Nodes())
        {
            if (i == children.Count || !ReferenceEquals(existing, children[i]))
            {
                return false;
            }

            i++;
        }

        return i == children.Count;
    }

    // A namespaced attribute keeps its local name: the decoder matches
    // attributes by local name, as xlink:href by href.
    private bool SyncAttributes(Element element, XElement xml, string? declarations, ComputedStyle before)
    {
        var wanted = new List<(string Name, string Value)>(element.Attributes.Count + 1);
        foreach (var attribute in element.Attributes)
        {
            if (attribute.Prefix == "xmlns" || attribute.LocalName == "xmlns" || attribute.Name == "style"
                || wanted.Exists(w => w.Name == attribute.LocalName))
            {
                continue;
            }

            wanted.Add((attribute.LocalName, attribute.Value));
        }

        if (declarations is not null)
        {
            wanted.Add(("style", declarations));
        }

        var i = 0;
        var same = true;
        foreach (var existing in xml.Attributes())
        {
            if (i == wanted.Count || existing.Name.LocalName != wanted[i].Name || existing.Value != wanted[i].Value)
            {
                same = false;
                break;
            }

            i++;
        }

        if (same && i == wanted.Count)
        {
            return false;
        }

        _change?.Before(xml, StrokeReachOf(before));
        xml.RemoveAttributes();
        foreach (var (name, value) in wanted)
        {
            xml.SetAttributeValue(name, value);
        }

        return true;
    }

    /// <summary>
    /// The authored style followed by each computed property the decoder
    /// could otherwise get wrong: one the element sets itself, or one whose
    /// value differs from what the decoder inherits or defaults to. An
    /// inherited value stays implicit, so a <c>&lt;use&gt;</c> instance still
    /// passes its own paint to the shapes it references. Null when there is
    /// none.
    /// </summary>
    private static string? Declarations(Element element, ComputedStyle style, ComputedStyle? parentStyle)
    {
        var authored = element.GetAttribute("style");
        var text = new StringBuilder(authored);
        foreach (var (id, name) in s_paintProperties)
        {
            var value = style.Get(id);
            var unset = PropertyRegistry.Inherits(id) && parentStyle is not null
                ? Equals(value, parentStyle.Get(id))
                : Equals(value, PropertyRegistry.InitialValue(id));
            if (unset && authored is null && !element.HasAttribute(name))
            {
                continue;
            }

            // The decoder hides on display none alone.
            if (id == PropertyId.Display && !IsKeyword(value, "none"))
            {
                continue;
            }

            Append(text, name, ValueText(id, value, style));
        }

        // CSS Transforms 1 §7: the cascade folds the transform attribute in
        // as a presentation attribute, so the computed value, none included,
        // replaces it. The origin and reference box apply to either.
        var transform = style.Get(PropertyId.Transform);
        if (parentStyle is null)
        {
            // The outermost svg's transform moves its CSS box, which carries the drawing.
            if (authored is not null || element.HasAttribute("transform"))
            {
                Append(text, "transform", "none");
            }
        }
        else if (TransformParser.AsList(transform) is not null || element.HasAttribute("transform"))
        {
            Append(text, "transform", ComputedStyle.ToCssText(transform));
            Append(text, "transform-origin", ComputedStyle.ToCssText(style.Get(PropertyId.TransformOrigin)));
            Append(text, "transform-box", ComputedStyle.ToCssText(style.Get(PropertyId.TransformBox)));
        }

        return text.Length == 0 ? null : text.ToString();
    }

    private static void Append(StringBuilder text, string name, string value)
        => text.Append(';').Append(name).Append(':').Append(value);

    // currentColor resolves against the element's own color, which the
    // decoder does not know when a style sheet sets it. The decoder reads an
    // opacity as a number.
    private static string ValueText(PropertyId id, CssValue value, ComputedStyle style)
        => value switch
        {
            CssKeyword { Name: var name } when name.Equals("currentColor", StringComparison.OrdinalIgnoreCase)
                => ComputedStyle.ToCssText(style.GetColor(PropertyId.Color)),
            CssPercentage { Value: var percent } when id is PropertyId.Opacity or PropertyId.FillOpacity
                or PropertyId.StrokeOpacity or PropertyId.StopOpacity or PropertyId.FloodOpacity
                => (percent / 100).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => ComputedStyle.ToCssText(value),
        };

    private static bool IsKeyword(CssValue value, string name)
        => value is CssKeyword { Name: var keyword } && keyword.Equals(name, StringComparison.OrdinalIgnoreCase);

    private Change? _change;

    private sealed class Node(XElement xml, ComputedStyle style)
    {
        public XElement Xml { get; } = xml;

        public ComputedStyle Style { get; set; } = style;

        public ComputedStyle? ParentStyle { get; set; }

        /// <summary>The document's mutation version at the last full sync; -2 before it.</summary>
        public int DomVersion { get; set; } = -2;

        /// <summary>The id a same-document href names.</summary>
        public string? Reference { get; set; }
    }

    // The document-wide id map an image renders with. A hit outside the
    // image's own svg marks the image as one that other svgs can change.
    // The change one Sync makes to an existing image: the shapes whose
    // attributes changed with their bounds before, or a change that redraws
    // everything.
    private sealed class Change(SvgImage? image)
    {
        private static readonly HashSet<string> s_shapes = ["rect", "circle", "ellipse", "line", "path", "polygon", "polyline"];

        private readonly List<(XElement Node, RectangleF Before, float Pad)> _shapes = [];
        private bool _full = image is null;

        /// <summary>Ids that an href in the synced svg points at.</summary>
        public HashSet<string> Referenced { get; } = [];

        public void Full() => _full = true;

        public void Before(XElement node, float strokeReach)
        {
            if (_full)
            {
                return;
            }

            var pad = strokeReach;
            if (!s_shapes.Contains(node.Name.LocalName) || InResource(node) || SvgImageDecoder.IsNonScalingStroke(node)
                || SvgImageDecoder.RootBounds(image!, node, pad) is not { } before)
            {
                _full = true;
                return;
            }

            _shapes.Add((node, before, pad));
        }

        /// <summary>The root user space region the change can touch, or null to redraw everything.</summary>
        public RectangleF? Region()
        {
            if (_full)
            {
                return null;
            }

            var region = RectangleF.Empty;
            foreach (var (node, before, pad) in _shapes)
            {
                if (Referenced.Count > 0 && node.AncestorsAndSelf().Any(e => e.Attribute("id") is { } id && Referenced.Contains(id.Value)))
                {
                    return null;
                }

                if (SvgImageDecoder.RootBounds(image!, node, MathF.Max(pad, StrokeReachAfter(node))) is not { } after)
                {
                    return null;
                }

                region = Union(Union(region, before), after);
            }

            return region;
        }

        private static float StrokeReachAfter(XElement node)
            => ElementOf(node) is { } element && For(element.OwnerDocument!)._nodes.TryGetValue(element, out var synced) ? StrokeReachOf(synced.Style) : 1f;

        // Content under defs, a paint server, clip path, mask, marker or symbol draws only where it is referenced.
        private static bool InResource(XElement node)
            => node.Ancestors().Any(a => a.Name.LocalName is "defs" or "clipPath" or "mask" or "marker" or "pattern" or "symbol"
                or "linearGradient" or "radialGradient" or "filter");

        private static RectangleF Union(RectangleF a, RectangleF b)
            => a.IsEmpty ? b : b.IsEmpty ? a : RectangleF.Union(a, b);
    }

    private sealed class Ids(InlineSvgScene scene, XElement root, bool paintServersOnly) : IReadOnlyDictionary<string, XElement>
    {
        public SvgImage? Owner { get; set; }

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out XElement value)
        {
            value = scene.Resolve(key);
            if (value is null
                || (paintServersOnly && value.Name.LocalName is not ("pattern" or "linearGradient" or "radialGradient")))
            {
                value = null;
                return false;
            }

            if (Owner is { } owner && !ReferenceEquals(value.AncestorsAndSelf().Last(), root))
            {
                owner.ReachesOtherSvgs = true;
            }

            return true;
        }

        public XElement this[string key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException(key);

        public bool ContainsKey(string key) => TryGetValue(key, out _);

        public IEnumerable<string> Keys => [];

        public IEnumerable<XElement> Values => [];

        public int Count => 0;

        public IEnumerator<KeyValuePair<string, XElement>> GetEnumerator() => Enumerable.Empty<KeyValuePair<string, XElement>>().GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>
/// The geometry of an element inside an inline svg. <see cref="BoundingBox"/>
/// is in the element's user space (SVG 2 §8.10); <see cref="UserToSvg"/> maps
/// that space to the content box of <see cref="Svg"/>, in CSS px, and
/// <see cref="UserToNearestViewport"/> to the space the nearest ancestor
/// svg is placed in.
/// <see cref="Path"/> is null for an element that is not a shape.
/// <see cref="StrokeWidth"/> is in user units.
/// </summary>
public sealed record SvgElementGeometry(
    Element Svg, Layout.Rect BoundingBox, Matrix3x2 UserToSvg, Matrix3x2 UserToNearestViewport, SixLabors.ImageSharp.Drawing.IPath? Path, bool EvenOdd, float StrokeWidth)
{
    /// <summary>The length of the outline; 0 for an element that is not a shape.</summary>
    public double TotalLength => Path is null ? 0 : SvgImageDecoder.OutlineLength(Path);

    /// <summary>The outline point <paramref name="distance"/> along it, clamped to the outline.</summary>
    public Vector2 PointAtLength(double distance)
        => Path is not null && SvgImageDecoder.PointAlong(Path, distance) is { } point ? point : Vector2.Zero;

    /// <summary>True when the user-space point is in the fill area by the fill rule.</summary>
    public bool IsPointInFill(double x, double y)
        => Path is not null && SvgImageDecoder.FillContains(Path, EvenOdd, new Vector2((float)x, (float)y));

    /// <summary>True when the user-space point is in the stroke area by the stroke width.</summary>
    public bool IsPointInStroke(double x, double y)
        => Path is not null && SvgImageDecoder.StrokeContains(Path, StrokeWidth, new Vector2((float)x, (float)y));

    /// <summary>The bounding box mapped into the svg's content box, as axis-aligned bounds.</summary>
    public Layout.Rect Bounds
    {
        get
        {
            var b = BoundingBox;
            Span<Vector2> corners =
            [
                Vector2.Transform(new Vector2((float)b.X, (float)b.Y), UserToSvg),
                Vector2.Transform(new Vector2((float)(b.X + b.Width), (float)b.Y), UserToSvg),
                Vector2.Transform(new Vector2((float)b.X, (float)(b.Y + b.Height)), UserToSvg),
                Vector2.Transform(new Vector2((float)(b.X + b.Width), (float)(b.Y + b.Height)), UserToSvg),
            ];
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            foreach (var c in corners)
            {
                left = Math.Min(left, c.X);
                top = Math.Min(top, c.Y);
                right = Math.Max(right, c.X);
                bottom = Math.Max(bottom, c.Y);
            }

            return new Layout.Rect(left, top, right - left, bottom - top);
        }
    }
}
