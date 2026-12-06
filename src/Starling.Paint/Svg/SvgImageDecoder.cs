// SPDX-License-Identifier: Apache-2.0
using System.Xml;
using System.Xml.Linq;
using Starling.Common.Image;
using Starling.Css.Values;

namespace Starling.Paint.Svg;

/// <summary>
/// Decodes an SVG document into a <see cref="DecodedImage"/> (straight
/// RGBA8888, top-down, tightly packed), the contract the native raster
/// decoders produce, so the engine treats a decoded SVG like a decoded PNG.
/// <see cref="SvgImage"/> draws a document at other sizes.
/// </summary>
public static class SvgImageDecoder
{
    /// <summary>
    /// Decode SVG <paramref name="utf8"/> bytes at the document's concrete
    /// size for the 300 x 150 default object size. <paramref name="currentColor"/>
    /// resolves <c>currentColor</c>, opaque black when null.
    /// </summary>
    /// <exception cref="SvgDecodeException">The bytes are not well-formed XML or have no <c>svg</c> root.</exception>
    public static DecodedImage Decode(ReadOnlySpan<byte> utf8, CssColor? currentColor = null)
        => SvgImage.Parse(utf8, currentColor, budget: null).PixelsAtConcreteSize(300, 150);

    /// <summary>Decode from an already-decoded SVG source string.</summary>
    public static DecodedImage DecodeText(string svg, CssColor? currentColor = null)
        => SvgImage.ParseText(svg, currentColor, budget: null).PixelsAtConcreteSize(300, 150);

    internal static XElement ParseRoot(string svg)
    {
        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings
            {
                // Parse the internal DTD subset so in-document <!ENTITY> definitions
                // expand (SVGs use them for repeated markup/values). XmlResolver=null
                // still blocks fetching any external DTD/entity, and the entity
                // character cap guards against billion-laughs expansion bombs.
                DtdProcessing = DtdProcessing.Parse,
                XmlResolver = null,
                MaxCharactersFromEntities = 10_000_000,
                CheckCharacters = false,
            };
            using var reader = XmlReader.Create(new System.IO.StringReader(svg), settings);
            doc = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new SvgDecodeException($"SVG is not well-formed XML: {ex.Message}", ex);
        }

        var root = doc.Root;
        if (root is null || !root.Name.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
        {
            throw new SvgDecodeException("SVG document has no <svg> root element.");
        }

        return root;
    }

    internal static string DecodeUtf8(ReadOnlySpan<byte> utf8)
    {
        // Strip a UTF-8 BOM if present, then decode. SVG is XML; the bytes we get
        // are virtually always UTF-8 in practice.
        if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF)
        {
            utf8 = utf8[3..];
        }

        return System.Text.Encoding.UTF8.GetString(utf8);
    }
}
