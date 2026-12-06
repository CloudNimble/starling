// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics.CodeAnalysis;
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
        _styleOf = styleOf;
        var changed = SyncElement(svg, styleOf, parentStyle: null, out var node);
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
        else if (changed || (image.ReachesOtherSvgs && image.SceneVersion != _version) || !Equals(image.CurrentColor, color))
        {
            image.Refresh(color, _version);
        }

        return image;
    }

    /// <summary>The style an element had at its last sync, or null when no
    /// sync has reached it.</summary>
    public ComputedStyle? LastStyle(Element element)
        => _nodes.TryGetValue(element, out var node) ? node.Style : null;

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
        }

        node = existing;
        node.Style = style;
        var changed = SyncAttributes(element, node.Xml, Declarations(element, style, parentStyle));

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

            changed = true;
        }

        return changed;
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
    private static bool SyncAttributes(Element element, XElement xml, string? declarations)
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

    private sealed class Node(XElement xml, ComputedStyle style)
    {
        public XElement Xml { get; } = xml;

        public ComputedStyle Style { get; set; } = style;
    }

    // The document-wide id map an image renders with. A hit outside the
    // image's own svg marks the image as one that other svgs can change.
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
