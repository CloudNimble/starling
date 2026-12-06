// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using System.Xml.Linq;
using SixLabors.ImageSharp;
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
    /// <summary>
    /// The clip region, or null when <paramref name="id"/> does not name a
    /// <c>&lt;clipPath&gt;</c> in the document of <paramref name="element"/>,
    /// in which case the property applies no clip.
    /// </summary>
    public static ClipShape? Resolve(Element? element, string? id, Rect borderBox)
    {
        if (element?.OwnerDocument is not { } document || string.IsNullOrEmpty(id)
            || document.GetElementById(id) is not { } clip
            || !string.Equals(clip.LocalName, "clipPath", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var scene = InlineSvgScene.For(document);
        var size = new Vector2((float)borderBox.Width, (float)borderBox.Height);
        return SvgImageDecoder.ClipPathRegion(
            scene.NodeOf(clip) ?? ToXml(clip),
            reference => document.GetElementById(reference) is { } target ? scene.NodeOf(target) ?? ToXml(target) : null,
            size,
            new RectangleF(0, 0, size.X, size.Y),
            Matrix3x2.CreateTranslation((float)borderBox.X, (float)borderBox.Y));
    }

    // An svg no layout has reached is not in the scene, so its markup is read
    // without the cascade.
    private static XElement ToXml(Element element)
    {
        var xml = new XElement(element.LocalName);
        foreach (var attribute in element.Attributes)
        {
            // An xlink:href names the use target as href does.
            if (attribute.Namespace is null || attribute.LocalName == "href")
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
