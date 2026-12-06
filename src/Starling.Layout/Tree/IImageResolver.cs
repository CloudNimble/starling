using Starling.Common.Image;
using Starling.Css.Cascade;
using Starling.Css.Values;
using Starling.Dom;

namespace Starling.Layout.Tree;

/// <summary>
/// Looks up the decoded image (if any) for an <c>&lt;img&gt;</c> element.
/// Populated upstream of layout — typically by the engine fetching and
/// decoding each <c>&lt;img src&gt;</c> before kicking off render.
/// </summary>
public interface IImageResolver
{
    /// <summary>
    /// Resolve <paramref name="element"/> to a decoded image. Returns
    /// <c>false</c> when the source could not be fetched / decoded; layout
    /// will fall back to the element's <c>alt</c> text in that case.
    /// </summary>
    bool TryResolve(Element element, out ResolvedImage image);

    /// <summary>
    /// Resolve a CSS <c>url(...)</c> reference (e.g. <c>background-image</c>)
    /// to a decoded raster or vector image. Returns <c>false</c> while the
    /// image is not loaded or failed.
    /// </summary>
    bool TryResolveUrl(string url, out ImageSource image);

    /// <summary>
    /// The image of the <c>image-set()</c> option this host uses (CSS Images 4
    /// §2.4), or null when none is usable. Defaults to a 1x display that
    /// renders every type; a resolver that knows the device scale and its
    /// decoders overrides it.
    /// </summary>
    BackgroundImage? SelectImageSetOption(IReadOnlyList<ImageSetOption> options)
        => CssBackground.SelectImageSetOption(options, deviceScale: 1, isTypeSupported: static _ => true);

    /// <summary>
    /// Resolve an inline <c>&lt;svg&gt;</c> element to a vector image.
    /// <paramref name="styleOf"/> returns the computed style of the svg and of
    /// each element in it, which supplies <c>currentColor</c> and the painting
    /// properties that document style sheets set. Returns <c>false</c> when SVG
    /// rendering is unavailable or the element yields no drawable geometry, so
    /// layout falls back to the element's accessible name. Defaults to no-op.
    /// </summary>
    bool TryResolveInlineSvg(Element svg, Func<Element, ComputedStyle> styleOf, out ResolvedImage image)
    {
        image = default;
        return false;
    }

    /// <summary>
    /// Brings the drawing of the laid-out or referenced inline
    /// <paramref name="svg"/> up to date with changes inside it:
    /// <paramref name="changed"/> holds elements whose attributes or styles
    /// changed, and <paramref name="childLists"/> elements whose children or
    /// text changed. <paramref name="contentSize"/> is the svg's content box
    /// in CSS px, or null when it has no box. The default asks for a rebuild.
    /// </summary>
    InlineSvgUpdate UpdateInlineSvg(Element svg, IReadOnlyCollection<Element> changed, IReadOnlyCollection<Element> childLists,
        Func<Element, ComputedStyle> styleOf, Size? contentSize)
        => InlineSvgUpdate.Rebuild.Instance;

    /// <summary>Changes whenever <see cref="TryResolve"/> or
    /// <see cref="TryResolveUrl"/> may answer a query differently than before.
    /// A resolver whose answers never change keeps the default 0.</summary>
    int Version => 0;
}

/// <summary>
/// A resolved image: its natural dimensions in CSS pixels, corrected for the
/// selected source's pixel density, and the raster or vector image to paint.
/// </summary>
public readonly record struct ResolvedImage(NaturalSize Natural, ImageSource Source);

/// <summary>What changed when an inline svg took in changes inside it.</summary>
public abstract record InlineSvgUpdate
{
    private InlineSvgUpdate()
    {
    }

    /// <summary>The svg's box must be built again: its size may have changed,
    /// or no build has drawn it yet.</summary>
    public sealed record Rebuild : InlineSvgUpdate
    {
        public static readonly Rebuild Instance = new();
    }

    /// <summary>The drawings of these svgs changed in paint alone: each within
    /// <c>Region</c> of its content box in CSS px, or whole when it is null.
    /// Empty when nothing drawn changed.</summary>
    public sealed record Repaint(IReadOnlyList<(Element Svg, Rect? Region)> Damage) : InlineSvgUpdate
    {
        public static readonly Repaint None = new([]);
    }
}

/// <summary>Resolver that never finds an image — every &lt;img&gt; falls back to alt text.</summary>
public sealed class NullImageResolver : IImageResolver
{
    public static NullImageResolver Instance { get; } = new();

    public bool TryResolve(Element element, out ResolvedImage image)
    {
        image = default;
        return false;
    }

    public bool TryResolveUrl(string url, out ImageSource image)
    {
        image = null!;
        return false;
    }
}
