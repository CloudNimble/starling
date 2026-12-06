// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using System.Xml.Linq;
using Starling.Dom;
using Starling.Layout;
using Starling.Paint.Svg;

namespace Starling.Paint.DisplayList;

/// <summary>
/// Resolves <c>clip-path: url(#id)</c> on a CSS box to the SVG
/// <c>&lt;clipPath&gt;</c> it names (CSS Masking 1 §14.3.5). The user space
/// origin is the top left of the border box, and objectBoundingBox units
/// span the border box.
/// </summary>
internal static class ClipPathReference
{
    // Bounds clip-path chains between clipPath elements, which also stops a cycle.
    private const int MaxDepth = 16;

    /// <summary>
    /// The clip region, or null when <paramref name="id"/> does not name a
    /// <c>&lt;clipPath&gt;</c> in the document of <paramref name="element"/>,
    /// in which case the property applies no clip.
    /// </summary>
    public static ClipShape? Resolve(Element? element, string? id, Rect borderBox)
        => element?.OwnerDocument is { } document ? Resolve(document, id, borderBox, 0) : null;

    private static ClipShape? Resolve(Document document, string? id, Rect box, int depth)
    {
        if (depth > MaxDepth || string.IsNullOrEmpty(id)
            || document.GetElementById(id) is not { } element
            || !string.Equals(element.LocalName, "clipPath", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var clip = ToXml(element);
        var boundingBoxUnits = string.Equals((string?)clip.Attribute("clipPathUnits"), "objectBoundingBox", StringComparison.Ordinal);
        var viewport = boundingBoxUnits ? Vector2.One : new Vector2((float)box.Width, (float)box.Height);

        // Child space → clip user space (the clipPath's transform) → bounding
        // box units, when used → CSS px at the border box.
        var toBox = boundingBoxUnits
            ? Matrix3x2.CreateScale((float)box.Width, (float)box.Height) * Matrix3x2.CreateTranslation((float)box.X, (float)box.Y)
            : Matrix3x2.CreateTranslation((float)box.X, (float)box.Y);
        var transform = SvgImageDecoder.ElementTransform(clip, viewport) * toBox;

        var parts = new List<ClipShape>();
        foreach (var child in clip.Elements())
        {
            if (SvgImageDecoder.ClipChildRegion(child, viewport, transform) is not { } part)
            {
                continue;
            }

            if (Resolve(document, SvgImageDecoder.UrlReference(child, "clip-path"), box, depth + 1) is { } childClip)
            {
                part = new ClipShape.Intersection(part, childClip);
            }

            parts.Add(part);
        }

        // An empty clipPath clips everything away.
        var region = parts.Count switch
        {
            0 => ClipShape.Empty.Instance,
            1 => parts[0],
            _ => new ClipShape.Union(parts),
        };

        return Resolve(document, SvgImageDecoder.UrlReference(clip, "clip-path"), box, depth + 1) is { } outer
            ? new ClipShape.Intersection(region, outer)
            : region;
    }

    // The decoder reads SVG markup, so the DOM subtree is handed to it as XML.
    private static XElement ToXml(Element element)
    {
        var xml = new XElement(element.LocalName);
        foreach (var attribute in element.Attributes)
        {
            if (attribute.Namespace is null)
            {
                xml.SetAttributeValue(attribute.LocalName, attribute.Value);
            }
        }

        foreach (var child in element.Children)
        {
            xml.Add(ToXml(child));
        }

        return xml;
    }
}
