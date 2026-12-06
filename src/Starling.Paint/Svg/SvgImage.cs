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
    private SvgImage(XElement root, SvgImageDecoder.PreparedDocument document, CssColor? currentColor, PixelBudget? budget)
        : base(budget)
    {
        Root = root;
        Document = document;
        Measure(currentColor);
    }

    /// <inheritdoc/>
    public override NaturalSize Natural => _natural;

    /// <inheritdoc/>
    public override long ByteSize => _byteSize;

    private NaturalSize _natural;
    private long _byteSize;

    internal XElement Root { get; }

    internal CssColor? CurrentColor { get; private set; }

    internal SvgImageDecoder.PreparedDocument Document { get; }

    internal (double X, double Y, double Width, double Height)? ViewBox { get; private set; }

    /// <summary>The <see cref="InlineSvgScene"/> version this image last drew from.</summary>
    internal int SceneVersion { get; private set; }

    /// <summary>True once a reference drew from another svg of the document.</summary>
    internal bool ReachesOtherSvgs { get; set; }

    /// <summary>An image over a retained tree that <see cref="InlineSvgScene"/> updates.</summary>
    internal static SvgImage FromTree(
        XElement root, SvgImageDecoder.PreparedDocument document, CssColor? currentColor, PixelBudget? budget, int sceneVersion)
        => new(root, document, currentColor, budget) { SceneVersion = sceneVersion };

    /// <summary>
    /// Takes in a change to the retained tree: the image measures itself
    /// again and draws again. <paramref name="changed"/>, in the root's user
    /// space, bounds every pixel the change can touch; the cached rasters
    /// redraw that region alone. Null redraws everything on next use.
    /// </summary>
    internal void Refresh(CssColor? currentColor, int sceneVersion, SixLabors.ImageSharp.RectangleF? changed)
    {
        var sameFrame = Equals(CurrentColor, currentColor);
        var (viewBox, natural) = (ViewBox, _natural);
        Measure(currentColor);
        SceneVersion = sceneVersion;
        if (changed is { } region && sameFrame && ViewBox == viewBox && _natural == natural)
        {
            // Culled shapes do not resolve their references, so what the last full draw found still holds.
            _changed = region;
            RepaintRasters();
            _changed = null;
        }
        else
        {
            ReachesOtherSvgs = false;
            DropRasters();
        }
    }

    // The region of the change being drawn, during RepaintRasters.
    private SixLabors.ImageSharp.RectangleF? _changed;

    protected override bool RenderChange(Span<byte> rgba, int width, int height, float scale)
        => _changed is { } region && SvgImageDecoder.RenderRegion(this, rgba, width, height, scale, region);

    private void Measure(CssColor? currentColor)
    {
        CurrentColor = currentColor;
        ViewBox = SvgViewport.ViewBox(SvgImageDecoder.RootAttribute(Root, "viewBox"));
        _natural = NaturalSizeOf(Root, ViewBox);
        // The page's image budget charges the raster at the default size, the
        // one most uses draw.
        var (width, height) = _natural.Concrete(300, 150);
        _byteSize = (long)Math.Ceiling(width) * (long)Math.Ceiling(height) * 4;
    }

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
        var root = SvgImageDecoder.ParseRoot(svg);
        return new SvgImage(root, SvgImageDecoder.Prepare(root), currentColor, budget);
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
