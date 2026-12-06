// SPDX-License-Identifier: Apache-2.0
using System.Xml.Linq;
using Starling.Common.Image;
using Starling.Css.Values;
using Starling.Dom.Svg;

namespace Starling.Paint.Svg;

/// <summary>
/// A parsed SVG document used as an image. It keeps the document and draws
/// it at the size and device scale each use asks for.
/// </summary>
public sealed class SvgImage : VectorImage
{
    private SvgImage(XElement root, CssColor? currentColor, PixelBudget? budget)
        : base(budget)
    {
        Root = root;
        CurrentColor = currentColor;
        Document = SvgImageDecoder.Prepare(root);
        ViewBox = SvgViewport.ViewBox(SvgImageDecoder.RootAttribute(root, "viewBox"));
        Natural = NaturalSizeOf(root, ViewBox);
        // The page's image budget charges the raster at the default size, the
        // one most uses draw.
        var (width, height) = Natural.Concrete(300, 150);
        ByteSize = (long)Math.Ceiling(width) * (long)Math.Ceiling(height) * 4;
    }

    /// <inheritdoc/>
    public override NaturalSize Natural { get; }

    /// <inheritdoc/>
    public override long ByteSize { get; }

    internal XElement Root { get; }

    internal CssColor? CurrentColor { get; }

    internal SvgImageDecoder.PreparedDocument Document { get; }

    internal (double X, double Y, double Width, double Height)? ViewBox { get; }

    /// <summary>
    /// Parses SVG <paramref name="utf8"/> bytes. <paramref name="currentColor"/>
    /// resolves <c>currentColor</c>, opaque black when null.
    /// <paramref name="budget"/> charges each raster the image caches; null
    /// for an image no page owns.
    /// </summary>
    /// <exception cref="SvgDecodeException">The bytes are not well-formed XML or have no <c>svg</c> root.</exception>
    public static SvgImage Parse(ReadOnlySpan<byte> utf8, CssColor? currentColor, PixelBudget? budget)
        => ParseText(SvgImageDecoder.DecodeUtf8(utf8), currentColor, budget);

    /// <inheritdoc cref="Parse(ReadOnlySpan{byte}, CssColor?, PixelBudget?)"/>
    public static SvgImage ParseText(string svg, CssColor? currentColor, PixelBudget? budget)
    {
        ArgumentNullException.ThrowIfNull(svg);
        return new SvgImage(SvgImageDecoder.ParseRoot(svg), currentColor, budget);
    }

    /// <inheritdoc/>
    protected override void Render(Span<byte> rgba, int width, int height, float scale)
        => SvgImageDecoder.Render(this, rgba, width, height, scale);

    /// <summary>
    /// SVG 2 §8.2 and CSS Images 3 §5.1: absolute <c>width</c> and
    /// <c>height</c> on the root are the natural size. The ratio is theirs
    /// when both are present, else the <c>viewBox</c>'s.
    /// </summary>
    private static NaturalSize NaturalSizeOf(XElement root, (double X, double Y, double Width, double Height)? viewBox)
        => NaturalSize.Partial(
            SvgViewport.AbsoluteLength(SvgImageDecoder.RootAttribute(root, "width")),
            SvgViewport.AbsoluteLength(SvgImageDecoder.RootAttribute(root, "height")),
            viewBox is { } box ? box.Width / box.Height : null);
}
