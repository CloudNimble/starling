// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;

namespace Starling.Dom.Svg;

/// <summary>
/// <see href="https://svgwg.org/svg2-draft/types.html#InterfaceSVGElement">SVG 2 §4.4.1</see>
/// <c>SVGElement</c>: an element in the SVG namespace. A local name that SVG 2
/// or CSS Masking defines gets the subclass of its interface (§4.3.3); any
/// other local name stays an <see cref="SvgElement"/>.
/// </summary>
public class SvgElement : Element
{
    public const string SvgNamespace = "http://www.w3.org/2000/svg";

    // The element interfaces of SVG 2 Appendix F (Element Index) and of CSS
    // Masking §5.1 and §7.1 (clipPath, mask). Animation and filter elements
    // stay SVGElement: Starling implements neither SMIL nor the filter DOM.
    private static readonly FrozenDictionary<string, Func<string, string, string?, SvgElement>> Interfaces =
        new Dictionary<string, Func<string, string, string?, SvgElement>>(StringComparer.Ordinal)
        {
            ["a"] = (q, l, p) => new SvgAElement(q, l, p),
            ["circle"] = (q, l, p) => new SvgCircleElement(q, l, p),
            ["clipPath"] = (q, l, p) => new SvgClipPathElement(q, l, p),
            ["defs"] = (q, l, p) => new SvgDefsElement(q, l, p),
            ["desc"] = (q, l, p) => new SvgDescElement(q, l, p),
            ["ellipse"] = (q, l, p) => new SvgEllipseElement(q, l, p),
            ["foreignObject"] = (q, l, p) => new SvgForeignObjectElement(q, l, p),
            ["g"] = (q, l, p) => new SvgGElement(q, l, p),
            ["image"] = (q, l, p) => new SvgImageElement(q, l, p),
            ["line"] = (q, l, p) => new SvgLineElement(q, l, p),
            ["linearGradient"] = (q, l, p) => new SvgLinearGradientElement(q, l, p),
            ["marker"] = (q, l, p) => new SvgMarkerElement(q, l, p),
            ["mask"] = (q, l, p) => new SvgMaskElement(q, l, p),
            ["metadata"] = (q, l, p) => new SvgMetadataElement(q, l, p),
            ["path"] = (q, l, p) => new SvgPathElement(q, l, p),
            ["pattern"] = (q, l, p) => new SvgPatternElement(q, l, p),
            ["polygon"] = (q, l, p) => new SvgPolygonElement(q, l, p),
            ["polyline"] = (q, l, p) => new SvgPolylineElement(q, l, p),
            ["radialGradient"] = (q, l, p) => new SvgRadialGradientElement(q, l, p),
            ["rect"] = (q, l, p) => new SvgRectElement(q, l, p),
            ["script"] = (q, l, p) => new SvgScriptElement(q, l, p),
            ["stop"] = (q, l, p) => new SvgStopElement(q, l, p),
            ["style"] = (q, l, p) => new SvgStyleElement(q, l, p),
            ["svg"] = (q, l, p) => new SvgSvgElement(q, l, p),
            ["switch"] = (q, l, p) => new SvgSwitchElement(q, l, p),
            ["symbol"] = (q, l, p) => new SvgSymbolElement(q, l, p),
            ["text"] = (q, l, p) => new SvgTextElement(q, l, p),
            ["textPath"] = (q, l, p) => new SvgTextPathElement(q, l, p),
            ["title"] = (q, l, p) => new SvgTitleElement(q, l, p),
            ["tspan"] = (q, l, p) => new SvgTSpanElement(q, l, p),
            ["use"] = (q, l, p) => new SvgUseElement(q, l, p),
            ["view"] = (q, l, p) => new SvgViewElement(q, l, p),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private List<(string Name, Action Changed)>? _observers;
    private SvgAnimatedString? _className;

    private protected SvgElement(string qualifiedName, string localName, string? prefix)
        : base(qualifiedName, localName, prefix, SvgNamespace)
    {
    }

    /// <summary>The local names that have an element interface of their own.
    /// </summary>
    public static IEnumerable<string> InterfaceLocalNames => Interfaces.Keys;

    /// <summary>Creates the element of the SVG namespace with this local name.
    /// Local names are case-sensitive.</summary>
    internal static SvgElement Create(string qualifiedName, string localName, string? prefix) =>
        Interfaces.TryGetValue(localName, out var create)
            ? create(qualifiedName, localName, prefix)
            : new SvgElement(qualifiedName, localName, prefix);

    /// <summary>Reflects <c>class</c>; deprecated in favor of <c>classList</c>.</summary>
    public new SvgAnimatedString ClassName => _className ??= new SvgAnimatedString(this, "class", xlink: false);

    /// <summary>The nearest ancestor <c>svg</c> element, or null.</summary>
    public SvgSvgElement? OwnerSVGElement
    {
        get
        {
            for (var node = ParentNode; node is not null; node = node.ParentNode)
            {
                if (node is SvgSvgElement svg)
                {
                    return svg;
                }
            }

            return null;
        }
    }

    /// <summary>The nearest ancestor that establishes an SVG viewport, or null.</summary>
    public SvgElement? ViewportElement
    {
        get
        {
            for (var node = ParentNode; node is not null; node = node.ParentNode)
            {
                if (node is SvgSvgElement or SvgSymbolElement or SvgImageElement or SvgForeignObjectElement)
                {
                    return (SvgElement)node;
                }
            }

            return null;
        }
    }

    /// <summary>Calls <paramref name="changed"/> after each change to an
    /// attribute with this local name, in any namespace, including removal.</summary>
    public void ObserveAttribute(string localName, Action changed)
    {
        ArgumentNullException.ThrowIfNull(localName);
        ArgumentNullException.ThrowIfNull(changed);
        (_observers ??= []).Add((localName, changed));
    }

    internal override void AttributeChangedSteps(AttrNode attribute)
    {
        if (_observers is null)
        {
            return;
        }

        for (int i = 0; i < _observers.Count; i++)
        {
            if (_observers[i].Name == attribute.LocalName)
            {
                _observers[i].Changed();
            }
        }
    }
}

/// <summary>The SVG members of other DOM interfaces.</summary>
public static class SvgDocumentMembers
{
    extension(Document document)
    {
        /// <summary>SVG 2 §5.13.1: the document element when it is an
        /// <c>svg</c> element; null otherwise.</summary>
        public SvgSvgElement? RootElement => document.DocumentElement as SvgSvgElement;
    }
}

/// <summary><c>SVGUnitTypes</c>: an interface with only constants, which
/// script cannot construct.</summary>
public sealed class SvgUnitTypes
{
    private SvgUnitTypes()
    {
    }
}
