// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using Starling.Css.Transforms;
using Starling.Css.Values;
using Starling.Paint.Compositing;
using Starling.Paint.DisplayList;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Starling.Common.Image;
using Starling.Dom.Svg;

namespace Starling.Paint.Svg;

/// <summary>
/// A pure-managed first-cut SVG rasterizer. Parses an SVG document and renders
/// the shapes real-world icons use into a backend-neutral
/// <see cref="DecodedImage"/> (straight RGBA8888, top-down, tightly packed),
/// matching the contract the OS-native raster decoders produce — so the engine
/// can treat a decoded SVG exactly like a decoded PNG.
/// </summary>
/// <remarks>
/// <para>
/// Rasterization runs on ImageSharp.Drawing (already the engine's paint
/// backend), keeping this firmly inside the managed-first interop policy: no
/// native code, no new dependency. It lives in <c>Starling.Paint</c> — the only
/// engine project that references ImageSharp.Drawing — rather than in the native
/// interop seam <c>Starling.Codecs</c>, which references only
/// <c>Starling.Common</c> and must not take a draw dependency.
/// </para>
/// <para>
/// Supported: <c>&lt;svg&gt;</c> (width/height/viewBox), <c>&lt;g&gt;</c>,
/// <c>&lt;path&gt;</c>, <c>&lt;rect&gt;</c> (incl. distinct rx/ry),
/// <c>&lt;circle&gt;</c>, <c>&lt;ellipse&gt;</c>, <c>&lt;line&gt;</c>,
/// <c>&lt;polyline&gt;</c>, <c>&lt;polygon&gt;</c>, <c>&lt;use&gt;</c>,
/// <c>&lt;symbol&gt;</c>; fill/stroke/stroke-width/fill-rule/opacity via
/// presentation attributes, <c>style="…"</c>, and flat <c>&lt;style&gt;</c>
/// class rules; <c>transform</c>; hex/rgb()/hsl()/named/currentColor colors;
/// <c>linearGradient</c>/<c>radialGradient</c> paint servers;
/// stroke-dasharray/dashoffset/linecap/linejoin/miterlimit; group opacity
/// compositing. Unknown elements and attributes are ignored gracefully.
/// </para>
/// <para>
/// Deferred (out of scope): <c>&lt;text&gt;</c>, <c>&lt;filter&gt;</c>,
/// <c>&lt;image&gt;</c>, markers, <c>&lt;clipPath&gt;</c>,
/// <c>patternUnits="objectBoundingBox"</c>.
/// </para>
/// </remarks>
public static partial class SvgImageDecoder
{
    /// <summary>The largest pattern tile edge in device pixels.</summary>
    private const int MaxTileDimension = 4096;

    /// <summary>
    /// Decode SVG <paramref name="utf8"/> bytes into a <see cref="DecodedImage"/>
    /// at the document's concrete size for the 300 x 150 default object size.
    /// <paramref name="currentColor"/> resolves <c>currentColor</c> references
    /// (defaults to opaque black). Throws <see cref="SvgDecodeException"/> on
    /// malformed XML or a document with no rasterizable root. Use
    /// <see cref="SvgImage"/> to draw the document at other sizes.
    /// </summary>
    public static DecodedImage Decode(ReadOnlySpan<byte> utf8, CssColor? currentColor = null)
        => SvgImage.Parse(utf8, currentColor, budget: null).PixelsAtConcreteSize(300, 150);

    /// <summary>Decode from an already-decoded SVG source string.</summary>
    public static DecodedImage DecodeText(string svg, CssColor? currentColor = null)
        => SvgImage.ParseText(svg, currentColor, budget: null).PixelsAtConcreteSize(300, 150);

    /// <summary>The parts of a document every render reads: its
    /// <c>&lt;style&gt;</c> rules, paint servers and elements by id.</summary>
    internal sealed record PreparedDocument(
        SvgStyleSheet Sheet,
        IReadOnlyDictionary<string, XElement> PaintServers,
        IReadOnlyDictionary<string, XElement> ElementsById);

    internal static PreparedDocument Prepare(XElement root)
    {
        var sheet = new SvgStyleSheet();
        CollectStyles(root, sheet);
        var (paintServers, elementsById) = CollectPaintServers(root);
        return new PreparedDocument(sheet, paintServers, elementsById);
    }

    internal static string? RootAttribute(XElement root, string localName) => Attr(root, localName);

    /// <summary>
    /// Draws <paramref name="image"/> into a <paramref name="width"/> x
    /// <paramref name="height"/> straight-alpha RGBA buffer. The view box, or
    /// one made from the natural size, maps onto the whole buffer through
    /// <c>preserveAspectRatio</c>. Without either, a user unit is a CSS pixel
    /// of <paramref name="scale"/> device pixels.
    /// </summary>
    internal static void Render(SvgImage image, Span<byte> rgba, int width, int height, float scale)
    {
        var root = image.Root;
        var natural = image.Natural;
        var box = image.ViewBox
            ?? (natural.Width is { } nw && natural.Height is { } nh ? (0d, 0d, nw, nh) : null);

        Matrix3x2 viewportTransform;
        Vector2 viewport;
        if (box is { } b)
        {
            var (sx, sy, tx, ty) = SvgViewport.ViewBoxTransform(b, Attr(root, "preserveAspectRatio"), width, height);
            viewportTransform = new Matrix3x2((float)sx, 0, 0, (float)sy, (float)tx, (float)ty);
            viewport = new Vector2((float)b.Width, (float)b.Height);
        }
        else
        {
            viewportTransform = Matrix3x2.CreateScale(scale);
            viewport = new Vector2(width / scale, height / scale);
        }

        var document = image.Document;
        var renderCtx = new SvgRenderContext(document.Sheet, document.PaintServers, document.ElementsById, viewport)
        {
            DeviceWidth = width,
            DeviceHeight = height,
            HostScale = scale,
        };

        var rootStyle = new SvgStyle { CurrentColor = ToImageSharpColor(image.CurrentColor) };

        // The DrawingCanvas Save(options) REPLACES the current transform rather
        // than composing it, so we compose transforms ourselves and always pass
        // the full accumulated matrix down the tree (mirroring how
        // ImageSharpBackend threads its own transform stack).
        using var raster = new Image<Rgba32>(width, height, new Rgba32(0, 0, 0, 0));
        raster.Mutate(imageCtx => imageCtx.Paint(canvas =>
        {
            // Render the <svg> root as an element (not just its children) so its
            // own presentation attributes — `fill="none"`, `stroke`,
            // `stroke-width`, … — apply and inherit down the tree. Many icons
            // (e.g. stroke-only line icons with fill="none" stroke="currentColor"
            // on the root) otherwise fall back to the default black fill and
            // paint as a solid blob.
            RenderElement(canvas, root, rootStyle, viewportTransform, renderCtx);
        }));

        // Pattern tiles and gradient offscreen layers were sampled lazily
        // during the Mutate above; now that rasterization is complete they
        // can be released.
        foreach (var disposable in renderCtx.Pending)
        {
            disposable.Dispose();
        }

        raster.CopyPixelDataTo(rgba);
    }

    /// <summary>
    /// Resolve the neutral <see cref="CssColor"/> the engine supplies for the SVG
    /// <c>currentColor</c> keyword into the adapter's ImageSharp colour. Keeping
    /// this conversion inside the decoder means the public Decode API carries no
    /// SixLabors type — the engine never constructs an ImageSharp colour.
    /// </summary>
    private static Color ToImageSharpColor(CssColor? color)
    {
        if (color is not { } c)
        {
            return Color.Black;
        }

        var srgb = c.ToSrgb();
        return Color.FromPixel(new Rgba32(srgb.R, srgb.G, srgb.B, srgb.A));
    }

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

    private static void RenderChildren(
        DrawingCanvas canvas, XElement parent, SvgStyle parentStyle, Matrix3x2 transform, SvgRenderContext ctx)
    {
        foreach (var el in parent.Elements())
        {
            RenderElement(canvas, el, parentStyle, transform, ctx);
        }
    }

    private static void RenderElement(
        DrawingCanvas canvas, XElement el, SvgStyle parentStyle, Matrix3x2 parentTransform, SvgRenderContext ctx)
    {
        string name = el.Name.LocalName;

        if (ctx.Cull is { } cull && ctx.RootToDevice is { } rootToDevice && ctx.Indirect == 0
            && el.Annotation<RetainedBounds>() is { } retained && retained.Viewport == ctx.Viewport
            && !Pad(TransformBounds(retained.Root, rootToDevice), 2f).IntersectsWith(cull))
        {
            return;
        }

        // Skip non-rendered containers (but their <style> was already harvested).
        // <pattern> / <linearGradient> / <radialGradient> are paint servers:
        // their content is resolved only when a shape references them via
        // fill="url(#id)", never inline. <symbol> is rendered via <use>.
        if (name is "defs" or "style" or "title" or "desc" or "metadata" or "symbol"
            or "clipPath" or "mask" or "pattern" or "linearGradient" or "radialGradient" or "filter" or "marker")
        {
            return;
        }

        // Resolve cascaded style: clone parent, apply class rules, then
        // presentation attributes, then style="…" (highest priority).
        var style = parentStyle.Clone();
        if (!ctx.Sheet.IsEmpty)
        {
            ctx.Sheet.Apply(style, name, Attr(el, "class"));
        }

        ApplyPresentationAttributes(style, el);
        style.ApplyStyleString(Attr(el, "style"));
        style.NonScalingStroke = IsNonScalingStroke(el);

        // display:none removes the element and its whole subtree.
        if (style.DisplayNone)
        {
            return;
        }

        // Compose this element's local transform onto the inherited one. SVG
        // applies the local transform first to a point, so for row-vector
        // matrices (point * M) the composition is local * parent.
        var transform = LocalTransform(el, ctx) * parentTransform;

        // clip-path="url(#id)": restrict this element and its subtree to the
        // referenced <clipPath> geometry (intersected with any enclosing clip).
        var savedClip = ctx.ClipDevice;
        PushClipPath(el, transform, ctx);
        try
        {
            // filter="url(#id)" / mask="url(#id)": render the element to an offscreen
            // layer, apply the effect, then composite. Skipped (rendered normally)
            // when the effect is unsupported or already mid-application.
            if (!ctx.ActiveEffects.Contains(el)
                && TryRenderWithEffects(canvas, el, style, transform, ctx))
            {
                return;
            }

            switch (name)
            {
                case "switch":
                    // Render only the first child whose conditional-processing
                    // attributes are all satisfied (SVG 1.1 §5.8).
                    foreach (var child in el.Elements())
                    {
                        if (SwitchChildMatches(child))
                        {
                            RenderElement(canvas, child, style, transform, ctx);
                            break;
                        }
                    }
                    break;
                case "svg" when el.Parent is not null:
                    // A nested <svg> establishes its own viewport: it offsets content
                    // by (x,y), optionally maps a viewBox, and clips to width×height.
                    RenderNestedSvg(canvas, el, style, transform, ctx);
                    break;
                case "g":
                case "svg":
                case "a":
                    // Group opacity compositing: a <g opacity=…> where opacity < 1
                    // must composite children into an offscreen layer first, then
                    // blend at the group opacity. Otherwise overlapping children
                    // double-blend through the inherited per-child Opacity.
                    // SVG 1.1 §14.6 / Compositing and Blending §7.
                    if (style.GroupOpacity < 1f - float.Epsilon && name == "g" && ctx.Cull is not null)
                    {
                        ctx.NeedsFullDraw = true;
                    }
                    else if (style.GroupOpacity < 1f - float.Epsilon && name == "g")
                    {
                        RenderGroupWithOpacity(canvas, el, style, transform, ctx);
                    }
                    else
                    {
                        RenderChildren(canvas, el, style, transform, ctx);
                    }

                    break;
                case "use":
                    RenderUse(canvas, el, style, transform, ctx);
                    break;
                case "text":
                    RenderText(canvas, el, style, transform, ctx);
                    break;
                case "path":
                    {
                        var p = SvgPathParser.Parse(Attr(el, "d"));
                        DrawShape(canvas, p, style, transform, ctx, owner: el);
                        RenderMarkers(canvas, p, style, transform, ctx);
                        break;
                    }
                case "rect":
                    DrawShape(canvas, BuildRect(el, ctx.Viewport), style, transform, ctx, owner: el);
                    break;
                case "circle":
                    DrawShape(canvas, BuildCircle(el, ctx.Viewport), style, transform, ctx, owner: el);
                    break;
                case "ellipse":
                    DrawShape(canvas, BuildEllipse(el, ctx.Viewport), style, transform, ctx, owner: el);
                    break;
                case "line":
                    {
                        var p = BuildLine(el, ctx.Viewport);
                        DrawShape(canvas, p, style, transform, ctx, strokeOnly: true, owner: el);
                        RenderMarkers(canvas, p, style, transform, ctx);
                        break;
                    }
                case "polyline":
                    {
                        var p = BuildPoly(el, close: false);
                        DrawShape(canvas, p, style, transform, ctx, owner: el);
                        RenderMarkers(canvas, p, style, transform, ctx);
                        break;
                    }
                case "polygon":
                    {
                        var p = BuildPoly(el, close: true);
                        DrawShape(canvas, p, style, transform, ctx, owner: el);
                        RenderMarkers(canvas, p, style, transform, ctx);
                        break;
                    }
                default:
                    // Unknown element: ignore but descend (some wrappers, e.g.
                    // <switch>, hold renderable children).
                    RenderChildren(canvas, el, style, transform, ctx);
                    break;
            }
        }
        finally
        {
            ctx.ClipDevice = savedClip;
        }
    }

    /// <summary>
    /// Render a <c>&lt;g opacity="…"&gt;</c> group into an offscreen layer,
    /// then blend the layer onto the canvas at the group opacity.
    /// SVG 1.1 §14.6 — group opacity forms an isolated compositing group.
    /// Uses <c>DrawingCanvas.SaveLayer</c> to open an isolated blend
    /// group and <c>DrawingCanvas.Restore</c> to composite it back.
    /// </summary>
    private static void RenderGroupWithOpacity(
        DrawingCanvas canvas, XElement el, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        float alpha = Math.Clamp(style.GroupOpacity, 0f, 1f);

        // Open an isolated compositing group; SaveLayer composites it at
        // BlendPercentage when Restore is called.
        canvas.SaveLayer(new SixLabors.ImageSharp.GraphicsOptions
        {
            BlendPercentage = alpha,
        });

        // Reset BOTH Opacity and GroupOpacity so children render fully opaque
        // inside the layer; the group opacity is applied at layer-flatten time
        // by Restore(), not by each child's own alpha multiplication.
        var childStyle = style.Clone();
        childStyle.Opacity = 1f;
        childStyle.GroupOpacity = 1f;

        RenderChildren(canvas, el, childStyle, transform, ctx);

        canvas.Restore();
    }

    /// <summary>
    /// Resolve a <c>&lt;use href="#id" x="…" y="…"/&gt;</c> reference and
    /// render the referenced element at the (x, y) offset. Handles both
    /// regular element references and <c>&lt;symbol&gt;</c> (renders its
    /// children). SVG 1.1 §5.6.
    /// </summary>
    private static void RenderUse(
        DrawingCanvas canvas, XElement useEl, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        // Guard against recursive <use> chains (self/indirect) overflowing the stack.
        if (ctx.RefDepth >= MaxRefDepth)
        {
            return;
        }

        // xlink:href and plain href are both valid in SVG 1.1/2.
        var href = Attr(useEl, "href") ?? Attr(useEl, "xlink:href");
        if (href is null || !href.StartsWith('#'))
        {
            return;
        }

        var refId = href[1..].Trim();
        if (refId.Length == 0)
        {
            return;
        }

        if (!ctx.ElementsById.TryGetValue(refId, out var refEl))
        {
            return;
        }

        float x = ParseLengthPct(Attr(useEl, "x"), ctx.Viewport.X) ?? 0;
        float y = ParseLengthPct(Attr(useEl, "y"), ctx.Viewport.Y) ?? 0;

        // Apply the (x,y) offset as an additional translation.
        var useTransform = Matrix3x2.CreateTranslation(x, y) * transform;

        // Cycle guard: skip if this target is already being expanded on the
        // current chain (also bounds branching self-references).
        if (!ctx.ActiveRefs.Add(refEl))
        {
            return;
        }

        ctx.RefDepth++;
        try
        {
            string refName = refEl.Name.LocalName;
            if (refName.Equals("symbol", StringComparison.OrdinalIgnoreCase))
            {
                // A <symbol> provides its own isolated viewport; render its children.
                RenderChildren(canvas, refEl, style, useTransform, ctx);
            }
            else
            {
                ctx.Indirect++;
                try
                {
                    RenderElement(canvas, refEl, style, useTransform, ctx);
                }
                finally
                {
                    ctx.Indirect--;
                }
            }
        }
        finally
        {
            ctx.RefDepth--;
            ctx.ActiveRefs.Remove(refEl);
        }
    }

    /// <summary>
    /// A <c>&lt;switch&gt;</c> child is selected when all of its conditional
    /// processing attributes pass. We satisfy no SVG extensions, so a non-empty
    /// <c>requiredExtensions</c> fails; <c>systemLanguage</c> must list English
    /// (our assumed UA language); <c>requiredFeatures</c> is treated as available.
    /// </summary>
    private static bool SwitchChildMatches(XElement child)
    {
        var ext = Attr(child, "requiredExtensions");
        if (!string.IsNullOrWhiteSpace(ext))
        {
            return false;
        }

        var lang = Attr(child, "systemLanguage");
        if (lang is not null)
        {
            bool en = false;
            foreach (var tag in lang.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                // Primary subtag match: "en", "en-US", … all satisfy "en".
                int dash = tag.IndexOf('-');
                var primary = dash < 0 ? tag : tag[..dash];
                if (primary.Equals("en", StringComparison.OrdinalIgnoreCase)) { en = true; break; }
            }
            if (!en)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Pivot a local transform about its <c>transform-origin</c>:
    /// <c>T(-o) · M · T(o)</c> so the element's own transform rotates/scales
    /// around the given point rather than the user-space origin. Only length
    /// origins (numbers / <c>px</c>) are honoured; keywords are ignored.
    /// </summary>
    /// <summary>
    /// CSS Transforms 1 §7: the element's local transform. A <c>transform</c>
    /// declaration in the style attribute overrides the <c>transform</c>
    /// attribute, and <c>none</c> removes it. Either applies about
    /// <c>transform-origin</c>, which defaults to 0 0 for SVG elements, within
    /// the <c>transform-box</c> reference box.
    /// </summary>
    private static Matrix3x2 LocalTransform(XElement el, SvgRenderContext ctx)
    {
        var css = SvgElementTransform.ParseValue(ReadStyleDeclaration(el, "transform"));
        if (css is not null && TransformParser.IsNone(css))
        {
            return Matrix3x2.Identity;
        }

        RectangleF? reference = null;
        TransformMatrix local;
        if (css is not null && TransformParser.TryParseList(css, out var list))
        {
            reference = ReferenceBox(el, ctx);
            local = list.ToMatrix(new TransformContext(reference.Value.Width, reference.Value.Height));
        }
        else
        {
            local = SvgElementTransform.ParseAttribute(Attr(el, "transform"));
        }

        if (local.IsIdentity)
        {
            return Matrix3x2.Identity;
        }

        var box = reference ?? ReferenceBox(el, ctx);
        var origin = SvgElementTransform.ParseValue(ReadInlineProperty(el, "transform-origin"));
        var (originX, originY, _) = origin is null ? (0d, 0d, 0d) : TransformOrigin.Resolve(origin, box.Width, box.Height);
        return SvgElementTransform.About(local, box.X + originX, box.Y + originY);
    }

    /// <summary>
    /// The <c>transform-box</c> reference box in user space: the nearest
    /// viewport for <c>view-box</c>, the initial value, and the object
    /// bounding box for the other values. The stroke boxes use the object
    /// bounding box without the stroke.
    /// </summary>
    private static RectangleF ReferenceBox(XElement el, SvgRenderContext ctx)
        => ReadInlineProperty(el, "transform-box")?.Trim().ToLowerInvariant() is "fill-box" or "content-box" or "stroke-box" or "border-box"
            ? ObjectBoundingBox(el, ctx, depth: 0) ?? RectangleF.Empty
            : new RectangleF(0, 0, ctx.Viewport.X, ctx.Viewport.Y);

    /// <summary>
    /// SVG 2 §8.10 object bounding box: a shape's geometry bounds, or for a
    /// container the union of its children's boxes after their transforms.
    /// Null when nothing has geometry.
    /// </summary>
    private static RectangleF? ObjectBoundingBox(XElement el, SvgRenderContext ctx, int depth)
    {
        if (GetShapePath(el, ctx) is { } path)
        {
            return GetPathBounds(path);
        }

        if (depth > MaxBoundingBoxDepth || el.Name.LocalName is not ("g" or "a" or "svg" or "switch"))
        {
            return null;
        }

        RectangleF? union = null;
        foreach (var child in el.Elements())
        {
            if (ObjectBoundingBox(child, ctx, depth + 1) is not { } bounds)
            {
                continue;
            }

            var mapped = TransformBounds(bounds, LocalTransform(child, ctx));
            union = union is { } u ? RectangleF.Union(u, mapped) : mapped;
        }

        return union;
    }

    private const int MaxBoundingBoxDepth = 64;

    private static RectangleF TransformBounds(RectangleF bounds, Matrix3x2 transform)
    {
        if (transform.IsIdentity)
        {
            return bounds;
        }

        var a = Vector2.Transform(new Vector2(bounds.Left, bounds.Top), transform);
        var b = Vector2.Transform(new Vector2(bounds.Right, bounds.Top), transform);
        var c = Vector2.Transform(new Vector2(bounds.Left, bounds.Bottom), transform);
        var d = Vector2.Transform(new Vector2(bounds.Right, bounds.Bottom), transform);
        var min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        var max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        return RectangleF.FromLTRB(min.X, min.Y, max.X, max.Y);
    }

    /// <summary>A declaration from the element's style attribute only, or null.</summary>
    internal static bool IsNonScalingStroke(XElement el)
        => ReadInlineProperty(el, "vector-effect")?.Trim().Equals("non-scaling-stroke", StringComparison.OrdinalIgnoreCase) == true;

    private static string? ReadStyleDeclaration(XElement el, string property)
    {
        var styleStr = Attr(el, "style");
        if (styleStr is null)
        {
            return null;
        }

        // CSS Syntax 3 §5.4.4: the last declaration of a property wins.
        string? value = null;
        foreach (var decl in styleStr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = decl.IndexOf(':');
            if (colon > 0 && decl.AsSpan(0, colon).Trim().Equals(property, StringComparison.OrdinalIgnoreCase))
            {
                value = decl[(colon + 1)..].Trim();
            }
        }

        return value;
    }

    /// <summary>
    /// Read a CSS property from an element's inline <c>style="…"</c>, falling
    /// back to a presentation attribute of the same name. Returns null if absent.
    /// </summary>
    private static string? ReadInlineProperty(XElement el, string property)
        => ReadStyleDeclaration(el, property) ?? Attr(el, property);

    /// <summary>Parse a <c>url(#id)</c> reference into its fragment id, or null.</summary>
    private static string? ParseUrlRef(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var v = value.TrimStart();
        if (!v.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        int close = v.IndexOf(')');
        if (close < 0)
        {
            return null;
        }

        var inner = v[4..close].Trim().Trim('"', '\'').Trim();
        if (!inner.StartsWith('#'))
        {
            return null;
        }

        inner = inner[1..].Trim();
        return inner.Length == 0 ? null : inner;
    }

    /// <summary>Resolve a shape/path element to its geometry in local user space.</summary>
    private static IPath? GetShapePath(XElement el, SvgRenderContext ctx) => el.Name.LocalName switch
    {
        "rect" => BuildRect(el, ctx.Viewport),
        "circle" => BuildCircle(el, ctx.Viewport),
        "ellipse" => BuildEllipse(el, ctx.Viewport),
        "path" => SvgPathParser.Parse(Attr(el, "d")),
        "polygon" => BuildPoly(el, close: true),
        "polyline" => BuildPoly(el, close: false),
        "line" => BuildLine(el, ctx.Viewport),
        _ => null,
    };

    /// <summary>
    /// Resolve an element's <c>clip-path="url(#id)"</c> and set
    /// <see cref="SvgRenderContext.ClipDevice"/> to the clip region in device
    /// pixels, intersected with any enclosing clip (CSS Masking §6 / SVG 1.1
    /// §14.3). The caller restores the previous value when the subtree ends.
    /// </summary>
    private static void PushClipPath(XElement el, Matrix3x2 transform, SvgRenderContext ctx)
    {
        var id = ParseUrlRef(ReadInlineProperty(el, "clip-path"));
        if (id is null
            || !ctx.ElementsById.TryGetValue(id, out var clipEl)
            || !clipEl.Name.LocalName.Equals("clipPath", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var objectBox = ObjectBoundingBox(el, ctx, depth: 0) ?? RectangleF.Empty;
        var region = ClipPathRegion(clipEl, reference => ctx.ElementsById.GetValueOrDefault(reference), ctx.Viewport, objectBox, transform);
        if (region is ClipShape.Empty)
        {
            ctx.ClipDevice = EmptyPath.ClosedPath;
            return;
        }

        var device = Backend.ImageSharpBackend.ToPath(region);

        // Nested clip: intersect with the enclosing region.
        if (ctx.ClipDevice is { } outer)
        {
            device = device.Clip(BooleanOperation.Intersection, outer);
        }

        ctx.ClipDevice = device;
    }

    /// <summary>
    /// <c>canvas.Save</c> that also applies the active <see cref="SvgRenderContext.ClipDevice"/>
    /// region (an Intersection clip) when one is set, so every draw stays inside
    /// the current <c>clip-path</c>.
    /// </summary>
    private static void SaveClipped(DrawingCanvas canvas, DrawingOptions options, SvgStyle style, SvgRenderContext ctx)
    {
        canvas.Save(options);
        if (ctx.ClipDevice is { } clip)
        {
            // Canvas.Clip maps the path through the active transform, but the
            // clip region is already in device space, so undo that transform.
            if (Matrix4x4.Invert(options.Transform, out var toLocal))
            {
                clip = clip.Transform(toLocal);
            }

            canvas.Clip(ClipOperation.Intersection, clip);
        }
    }

    /// <summary>
    /// Render a nested <c>&lt;svg&gt;</c> viewport: offset content by its (x, y),
    /// map an optional <c>viewBox</c> (xMidYMid meet), and clip everything to its
    /// width×height rectangle (SVG 1.1 §7.9). The clip is restored by the caller.
    /// </summary>
    private static void RenderNestedSvg(
        DrawingCanvas canvas, XElement el, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        float x = ParseLengthPct(Attr(el, "x"), ctx.Viewport.X) ?? 0;
        float y = ParseLengthPct(Attr(el, "y"), ctx.Viewport.Y) ?? 0;
        float w = ParseLengthPct(Attr(el, "width"), ctx.Viewport.X) ?? ctx.Viewport.X;
        float h = ParseLengthPct(Attr(el, "height"), ctx.Viewport.Y) ?? ctx.Viewport.Y;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        // Clip to the viewport rectangle (device space), intersected with any
        // enclosing clip. The caller's finally restores ctx.ClipDevice.
        IPath device = new RectanglePolygon(x, y, w, h).Transform(To4x4(transform));
        if (ctx.ClipDevice is { } outer)
        {
            device = device.Clip(BooleanOperation.Intersection, outer);
        }

        ctx.ClipDevice = device;

        // Content transform: translate by (x, y), then map a viewBox if present.
        var inner = Matrix3x2.CreateTranslation(x, y) * transform;
        if (SvgViewport.ViewBox(Attr(el, "viewBox")) is { } v)
        {
            var (sx, sy, tx, ty) = SvgViewport.ViewBoxTransform(v, Attr(el, "preserveAspectRatio"), w, h);
            inner = new Matrix3x2((float)sx, 0, 0, (float)sy, (float)tx, (float)ty) * inner;
        }

        RenderChildren(canvas, el, style, inner, ctx);
    }

    /// <summary>Device-space scale factor (x-axis length) of a transform.</summary>
    private static float DeviceScale(Matrix3x2 m)
    {
        float s = MathF.Sqrt(m.M11 * m.M11 + m.M12 * m.M12);
        return s <= 0 ? 1f : s;
    }

    /// <summary>
    /// If <paramref name="el"/> carries a supported <c>filter</c> and/or
    /// <c>mask</c>, render its raw content into an offscreen device-size layer,
    /// apply the effect(s), composite the result, and return true. Returns false
    /// (so the caller renders normally) when neither effect applies or the filter
    /// primitive is unsupported.
    /// </summary>
    private static bool TryRenderWithEffects(
        DrawingCanvas canvas, XElement el, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        XElement? filterEl = ResolveEffect(el, "filter", "filter", ctx);
        XElement? maskEl = ResolveEffect(el, "mask", "mask", ctx);
        // Recursion guard: skip an effect whose resource is already being applied
        // (a <mask>/<filter> that references itself through its own content).
        if (filterEl is not null && ctx.ActiveEffects.Contains(filterEl))
        {
            filterEl = null;
        }

        if (maskEl is not null && ctx.ActiveEffects.Contains(maskEl))
        {
            maskEl = null;
        }

        // Compositing and Blending 1 §5.3: mix-blend-mode blends the element's
        // whole rendering, its subtree included, with the backdrop.
        var blend = style.BlendMode;
        if (filterEl is null && maskEl is null && blend == BlendMode.Normal)
        {
            return false;
        }

        if (ctx.Cull is not null)
        {
            ctx.NeedsFullDraw = true;
            return true;
        }

        if (ctx.DeviceWidth <= 0 || ctx.DeviceHeight <= 0)
        {
            return false;
        }

        // Render the element's raw content (effect suppressed) into a layer.
        var layer = new Image<Rgba32>(ctx.DeviceWidth, ctx.DeviceHeight, new Rgba32(0, 0, 0, 0));
        ctx.ActiveEffects.Add(el);
        try
        {
            layer.Mutate(c => c.Paint(lc => RenderElement(lc, el, style, transform, ctx)));
        }
        finally
        {
            ctx.ActiveEffects.Remove(el);
        }

        try
        {
            if (filterEl is not null)
            {
                ctx.ActiveEffects.Add(filterEl);
                Image<Rgba32>? filtered;
                try { filtered = ApplyFilter(layer, filterEl, el, transform, ctx); }
                finally { ctx.ActiveEffects.Remove(filterEl); }
                if (filtered is null)
                {
                    // Unsupported primitive — fall back to a normal (unfiltered) render.
                    layer.Dispose();
                    return false;
                }
                if (!ReferenceEquals(filtered, layer))
                {
                    layer.Dispose();
                    layer = filtered;
                }
            }

            if (maskEl is not null)
            {
                ctx.ActiveEffects.Add(maskEl);
                try { ApplyMask(layer, maskEl, style, transform, ctx); }
                finally { ctx.ActiveEffects.Remove(maskEl); }
            }
        }
        catch
        {
            // Any effect failure (e.g. a pathological filter value) falls back to
            // an unfiltered render rather than failing the whole decode.
            layer.Dispose();
            return false;
        }

        if (blend == BlendMode.Normal)
        {
            canvas.DrawImage(
                layer,
                new Rectangle(0, 0, ctx.DeviceWidth, ctx.DeviceHeight),
                new RectangleF(0, 0, ctx.DeviceWidth, ctx.DeviceHeight),
                KnownResamplers.NearestNeighbor);
        }
        else
        {
            BlendOntoCanvas(canvas, layer, blend);
        }

        ctx.Pending.Add(layer);
        return true;
    }

    /// <summary>Blends a canvas-sized <paramref name="layer"/> over what the
    /// canvas holds so far.</summary>
    private static void BlendOntoCanvas(DrawingCanvas canvas, Image<Rgba32> layer, BlendMode mode)
    {
        var width = layer.Width;
        var height = layer.Height;
        var pixels = new Rgba32[width * height];
        layer.CopyPixelDataTo(pixels);
        canvas.Save(new DrawingOptions { Transform = Matrix4x4.Identity });
        canvas.Apply(new RectanglePolygon(0, 0, width, height), c => c.ProcessPixelRowsAsVector4(
            (backdrop, offset) =>
            {
                if (offset.Y < 0 || offset.Y >= height || offset.X < 0 || offset.X >= width)
                {
                    return;
                }

                var count = Math.Min(backdrop.Length, width - offset.X);
                LayerComposite.CompositeRow(mode, pixels.AsSpan((offset.Y * width) + offset.X, count), backdrop[..count]);
            },
            PixelConversionModifiers.Premultiply));
        canvas.Restore();
    }

    /// <summary>Resolve an <c>attr="url(#id)"</c> effect reference to its element of the expected name.</summary>
    private static XElement? ResolveEffect(XElement el, string attr, string expectedName, SvgRenderContext ctx)
    {
        var id = ParseUrlRef(ReadInlineProperty(el, attr));
        if (id is null || !ctx.ElementsById.TryGetValue(id, out var fe))
        {
            return null;
        }

        return fe.Name.LocalName.Equals(expectedName, StringComparison.OrdinalIgnoreCase) ? fe : null;
    }

    /// <summary>
    /// Runs the primitives of a <c>&lt;filter&gt;</c> over a rendered layer
    /// (Filter Effects 1 §9). Each primitive reads <c>in</c> (and <c>in2</c>):
    /// <c>SourceGraphic</c>, <c>SourceAlpha</c> or an earlier <c>result</c>,
    /// and the previous primitive's output when absent or unknown. Supports
    /// <c>feGaussianBlur</c>, <c>feOffset</c>, <c>feFlood</c> and
    /// <c>feBlend</c>; other primitives are skipped. Returns the last output,
    /// or null when no primitive is supported so the caller renders the
    /// element unfiltered.
    /// </summary>
    private static Image<Rgba32>? ApplyFilter(
        Image<Rgba32> layer, XElement filterEl, XElement el, Matrix3x2 transform, SvgRenderContext ctx)
    {
        float scale = DeviceScale(transform);
        var results = new Dictionary<string, Image<Rgba32>>(StringComparer.Ordinal);
        var outputs = new List<Image<Rgba32>>();
        Image<Rgba32>? sourceAlpha = null;
        Image<Rgba32>? previous = null;

        Image<Rgba32> Input(string? reference)
        {
            switch (reference?.Trim())
            {
                case "SourceGraphic":
                    return layer;
                case "SourceAlpha":
                    if (sourceAlpha is null)
                    {
                        sourceAlpha = AlphaOnly(layer);
                        outputs.Add(sourceAlpha);
                    }

                    return sourceAlpha;
                case { Length: > 0 } name when results.TryGetValue(name, out var named):
                    return named;
                default:
                    return previous ?? layer;
            }
        }

        foreach (var prim in filterEl.Elements())
        {
            Image<Rgba32>? output = prim.Name.LocalName switch
            {
                "feGaussianBlur" => Blur(Input(Attr(prim, "in")), prim, scale),
                "feOffset" => Offset(Input(Attr(prim, "in")), prim, scale),
                "feFlood" => Flood(layer, prim, el, transform, ctx),
                "feBlend" => Blend(Input(Attr(prim, "in")), Input(Attr(prim, "in2")),
                    BlendModes.FromKeyword((Attr(prim, "mode") ?? "normal").Trim().ToLowerInvariant())),
                _ => null,
            };
            if (output is null)
            {
                continue;
            }

            outputs.Add(output);
            previous = output;
            if (Attr(prim, "result")?.Trim() is { Length: > 0 } result)
            {
                results[result] = output;
            }
        }

        foreach (var image in outputs)
        {
            if (!ReferenceEquals(image, previous))
            {
                image.Dispose();
            }
        }

        return previous;
    }

    private static Image<Rgba32> Blur(Image<Rgba32> input, XElement prim, float scale)
    {
        var sd = (Attr(prim, "stdDeviation") ?? "0").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        float sigma = sd.Length > 0 && float.TryParse(sd[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f;
        // Clamp to the layer extent: a blur wider than the image adds nothing
        // visible and a huge kernel can throw or stall.
        sigma = Math.Clamp(sigma * scale, 0f, Math.Max(input.Width, input.Height));
        var output = input.Clone();
        if (sigma > 0.01f)
        {
            try { LayerBlur.Blur(output, sigma, BlurEdge.Transparent); }
            catch { /* degrade to the unblurred input */ }
        }

        return output;
    }

    private static Image<Rgba32> Offset(Image<Rgba32> input, XElement prim, float scale)
    {
        float dx = (ParseLength(Attr(prim, "dx")) ?? 0) * scale;
        float dy = (ParseLength(Attr(prim, "dy")) ?? 0) * scale;
        var shifted = new Image<Rgba32>(input.Width, input.Height, new Rgba32(0, 0, 0, 0));
        shifted.Mutate(x => x.DrawImage(input, new Point((int)MathF.Round(dx), (int)MathF.Round(dy)), 1f));
        return shifted;
    }

    private static Image<Rgba32> Flood(Image<Rgba32> layer, XElement prim, XElement el, Matrix3x2 transform, SvgRenderContext ctx)
    {
        var color = SvgColor.TryParse(Attr(prim, "flood-color") ?? "black", Color.Black, out var fc, out var none) && !none
            ? fc : Color.Black;
        if (float.TryParse(Attr(prim, "flood-opacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out var fo))
        {
            color = ApplyAlpha(color, Math.Clamp(fo, 0f, 1f)) ?? color;
        }

        var region = FilterRegion(el, transform, ctx);
        var flood = new Image<Rgba32>(layer.Width, layer.Height, new Rgba32(0, 0, 0, 0));
        flood.Mutate(x => x.Paint(c => c.Fill(Brushes.Solid(color), new RectanglePolygon(region))));
        return flood;
    }

    /// <summary>Filter Effects 1 §15.4 <c>feBlend</c>: <paramref name="source"/>
    /// blended over <paramref name="backdrop"/>.</summary>
    private static Image<Rgba32> Blend(Image<Rgba32> source, Image<Rgba32> backdrop, BlendMode mode)
    {
        var output = backdrop.Clone();
        LayerComposite.CompositeOnto(output, source, mode);
        return output;
    }

    /// <summary>Filter Effects 1 §9.5 <c>SourceAlpha</c>: black with the
    /// source's alpha.</summary>
    private static Image<Rgba32> AlphaOnly(Image<Rgba32> layer)
    {
        var alpha = layer.Clone();
        alpha.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                foreach (ref var pixel in rows.GetRowSpan(y))
                {
                    pixel = new Rgba32(0, 0, 0, pixel.A);
                }
            }
        });
        return alpha;
    }

    /// <summary>Device-space rectangle covering an element's geometry (its filter region).</summary>
    private static RectangleF FilterRegion(XElement el, Matrix3x2 transform, SvgRenderContext ctx)
    {
        var p = GetShapePath(el, ctx);
        if (p is not null)
        {
            return p.Transform(To4x4(transform)).Bounds;
        }

        return new RectangleF(0, 0, ctx.DeviceWidth, ctx.DeviceHeight);
    }

    /// <summary>
    /// Apply a luminance <c>&lt;mask&gt;</c> to a rendered layer: render the mask
    /// content to its own layer, then multiply the element layer's alpha by the
    /// mask's luminance×alpha per pixel (SVG 1.1 §14.4).
    /// </summary>
    private static void ApplyMask(
        Image<Rgba32> layer, XElement maskEl, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        using var maskLayer = new Image<Rgba32>(layer.Width, layer.Height, new Rgba32(0, 0, 0, 0));
        var maskStyle = new SvgStyle { CurrentColor = style.CurrentColor };
        maskLayer.Mutate(c => c.Paint(mc =>
        {
            foreach (var child in maskEl.Elements())
            {
                ctx.Indirect++;
                try
                {
                    RenderElement(mc, child, maskStyle, transform, ctx);
                }
                finally
                {
                    ctx.Indirect--;
                }
            }
        }));

        int w = layer.Width, h = layer.Height;
        var mk = new byte[w * h * 4];
        maskLayer.CopyPixelDataTo(mk);

        // Multiply the element layer's alpha by the mask's luminance×alpha, in place.
        layer.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < h; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 4;
                    float lum = (0.2126f * mk[o] + 0.7152f * mk[o + 1] + 0.0722f * mk[o + 2]) / 255f;
                    float maskAlpha = lum * (mk[o + 3] / 255f);
                    ref var px = ref row[x];
                    px.A = (byte)Math.Clamp((int)MathF.Round(px.A * maskAlpha), 0, 255);
                }
            }
        });
    }

    private static readonly string[] FallbackFontFamilies =
        ["Arial", "Helvetica", "Liberation Sans", "DejaVu Sans", "Segoe UI"];

    /// <summary>Resolve a font for a text run: the element's font-family (first
    /// that the system has and the font library can read) at its font-size,
    /// else a common fallback.</summary>
    private static Font ResolveFont(XElement el, float size)
    {
        if (size <= 0)
        {
            size = 16f;
        }

        var fam = ReadInlineProperty(el, "font-family");
        if (fam is not null)
        {
            foreach (var name in fam.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (TryGetLoadableSystemFamily(name.Trim('\'', '"', ' '), out var family))
                {
                    return family.CreateFont(size, FontStyle.Regular);
                }
            }
        }

        foreach (var name in FallbackFontFamilies)
        {
            if (TryGetLoadableSystemFamily(name, out var family))
            {
                return family.CreateFont(size, FontStyle.Regular);
            }
        }

        foreach (var family in SystemFonts.Families)
        {
            if (LoadableFontFaces.CanLoad(family, FontStyle.Regular))
            {
                return family.CreateFont(size, FontStyle.Regular);
            }
        }

        return SystemFonts.Families.First().CreateFont(size, FontStyle.Regular);
    }

    private static bool TryGetLoadableSystemFamily(string name, out FontFamily family)
        => SystemFonts.TryGet(name, out family) && LoadableFontFaces.CanLoad(family, FontStyle.Regular);

    /// <summary>
    /// Render a <c>&lt;text&gt;</c> element and its <c>&lt;tspan&gt;</c> runs.
    /// A minimal left-to-right layout: each run advances the pen by its measured
    /// width; <c>&lt;tspan&gt;</c> honours dx/dy, absolute x/y, fill and font-size.
    /// Best-effort — any failure leaves the text unpainted rather than throwing.
    /// </summary>
    private static void RenderText(
        DrawingCanvas canvas, XElement el, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        try
        {
            SvgStyle? runStyle = null;
            XElement? runOwner = null;
            foreach (var run in TextRuns(el, ctx.Viewport))
            {
                if (!ReferenceEquals(run.Owner, runOwner))
                {
                    runOwner = run.Owner;
                    runStyle = style;
                    if (!ReferenceEquals(run.Owner, el))
                    {
                        runStyle = style.Clone();
                        ApplyPresentationAttributes(runStyle, run.Owner);
                        runStyle.ApplyStyleString(Attr(run.Owner, "style"));
                    }
                }

                if (!runStyle!.Visible)
                {
                    continue;
                }

                canvas.Save(new DrawingOptions { Transform = To4x4(transform) });
                canvas.DrawText(new TextBlock(run.Text, run.Options), run.Origin, -1, Brushes.Solid(runStyle.EffectiveFill() ?? Color.Black), null);
                canvas.Restore();
            }
        }
        catch
        {
            // Text is best-effort; never let a font/layout failure break the raster.
        }
    }

    /// <summary>
    /// The glyph outlines of a <c>&lt;text&gt;</c> element in its user space,
    /// laid out as <see cref="RenderText"/> lays it out; null when it has none.
    /// </summary>
    private static ComplexPolygon? TextOutline(XElement el, Vector2 viewport)
    {
        try
        {
            var glyphs = new List<IPath>();
            foreach (var run in TextRuns(el, viewport))
            {
                glyphs.AddRange(SixLabors.ImageSharp.Drawing.Text.TextBuilder.GeneratePaths(run.Text, new TextOptions(run.Options) { Origin = run.Origin }));
            }

            return glyphs.Count == 0 ? null : new ComplexPolygon(glyphs);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The glyph cells of each text run: its advance box, owned by the
    /// text or tspan that holds the run, in paint order.</summary>
    internal static IEnumerable<(XElement Owner, RectangleF Cell)> TextCells(XElement el, Vector2 viewport)
    {
        foreach (var run in TextRuns(el, viewport))
        {
            var advance = TextMeasurer.MeasureAdvance(run.Text, new TextOptions(run.Options) { Origin = Vector2.Zero });
            yield return (run.Owner, new RectangleF(run.Origin.X, run.Origin.Y, advance.Width, advance.Height));
        }
    }

    /// <summary>One run of text, the element that owns it, and where its top-left starts.</summary>
    private readonly record struct TextRun(string Text, XElement Owner, TextOptions Options, PointF Origin);

    // A first cut of SVG text layout: x and y on the text and its tspans,
    // dx and dy on tspans, one line, XML white space collapsed.
    private static IEnumerable<TextRun> TextRuns(XElement el, Vector2 viewport)
    {
        float penX = ParseLengthPct(Attr(el, "x"), viewport.X) ?? 0;
        float penY = ParseLengthPct(Attr(el, "y"), viewport.Y) ?? 0;
        float size = ParseLength(ReadInlineProperty(el, "font-size")) ?? 16f;

        foreach (var node in el.Nodes())
        {
            if (node is XText t)
            {
                if (Run(t.Value, el, size, ref penX, penY) is { } run)
                {
                    yield return run;
                }
            }
            else if (node is XElement child
                     && child.Name.LocalName.Equals("tspan", StringComparison.OrdinalIgnoreCase)
                     && ReadInlineProperty(child, "display")?.Trim() is not "none")
            {
                penX += ParseLength(Attr(child, "dx")) ?? 0;
                float runY = penY + (ParseLength(Attr(child, "dy")) ?? 0);
                if (ParseLengthPct(Attr(child, "x"), viewport.X) is { } ax)
                {
                    penX = ax;
                }

                if (ParseLengthPct(Attr(child, "y"), viewport.Y) is { } ay)
                {
                    runY = ay;
                }

                float tsize = ParseLength(ReadInlineProperty(child, "font-size")) ?? size;
                foreach (var tn in child.Nodes())
                {
                    if (tn is XText tt && Run(tt.Value, child, tsize, ref penX, runY) is { } run)
                    {
                        yield return run;
                    }
                }
            }
        }

        static TextRun? Run(string text, XElement owner, float size, ref float penX, float penY)
        {
            text = System.Text.RegularExpressions.Regex.Replace(text, "\\s+", " ");
            if (text.Length == 0 || text == " ")
            {
                return null;
            }

            var font = ResolveFont(owner, size);
            var options = new TextOptions(font) { FontFallbackResolver = ImageSharpFontLookup.SystemFallback };

            // SVG y is the baseline; ImageSharp lays out from the top, so lift by the ascent.
            float ascent = font.FontMetrics.HorizontalMetrics.Ascender / (float)font.FontMetrics.UnitsPerEm * font.Size;
            var run = new TextRun(text, owner, options, new PointF(penX, penY - ascent));
            penX += TextMeasurer.MeasureAdvance(text, options).Width;
            return run;
        }
    }

    /// <summary>
    /// Render <c>marker-start/-mid/-end</c> glyphs at a shape's vertices (SVG 1.1
    /// §11.6). Vertices come from the flattened path: the first point gets the
    /// start marker, the last the end marker, interior points the mid marker.
    /// Best-effort and bounded so a long path can't explode the marker count.
    /// </summary>
    private static void RenderMarkers(
        DrawingCanvas canvas, IPath? path, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        if (path is null
            || (style.MarkerStart is null && style.MarkerMid is null && style.MarkerEnd is null))
        {
            return;
        }

        if (ctx.Cull is not null)
        {
            ctx.NeedsFullDraw = true;
            return;
        }

        try
        {
            var pts = new List<PointF>();
            foreach (var sub in path.Flatten())
            {
                var span = sub.Points.Span;
                for (int i = 0; i < span.Length; i++)
                {
                    pts.Add(span[i]);
                }
            }
            if (pts.Count == 0)
            {
                return;
            }

            // Only place interior (mid) markers for modest vertex counts so a
            // densely-flattened curve can't render thousands of glyphs.
            bool doMid = style.MarkerMid is not null && pts.Count <= 200;
            for (int i = 0; i < pts.Count; i++)
            {
                string? id = i == 0 ? style.MarkerStart
                    : i == pts.Count - 1 ? style.MarkerEnd
                    : (doMid ? style.MarkerMid : null);
                if (id is not null)
                {
                    RenderOneMarker(canvas, id, pts[i], style, transform, ctx);
                }
            }
        }
        catch
        {
            // Markers are best-effort; never break the raster.
        }
    }

    private static void RenderOneMarker(
        DrawingCanvas canvas, string markerId, PointF point, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        if (!ctx.ElementsById.TryGetValue(markerId, out var marker)
            || !marker.Name.LocalName.Equals("marker", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!ctx.ActiveRefs.Add(marker))
        {
            return; // marker cycle
        }

        try
        {
            float refX = ParseLength(Attr(marker, "refX")) ?? 0;
            float refY = ParseLength(Attr(marker, "refY")) ?? 0;
            // markerUnits: strokeWidth (default) scales the marker by the stroke width.
            var units = Attr(marker, "markerUnits") ?? "strokeWidth";
            float scale = units.Equals("userSpaceOnUse", StringComparison.OrdinalIgnoreCase)
                ? 1f
                : (style.StrokeWidth > 0 ? style.StrokeWidth : 1f);

            // contentPoint -> anchor at refX/refY -> scale -> place at the vertex -> element transform.
            var mt = Matrix3x2.CreateTranslation(-refX, -refY)
                   * Matrix3x2.CreateScale(scale)
                   * Matrix3x2.CreateTranslation(point.X, point.Y)
                   * transform;

            var markerStyle = new SvgStyle { CurrentColor = style.CurrentColor };
            foreach (var child in marker.Elements())
            {
                ctx.Indirect++;
                try
                {
                    RenderElement(canvas, child, markerStyle, mt, ctx);
                }
                finally
                {
                    ctx.Indirect--;
                }
            }
        }
        finally
        {
            ctx.ActiveRefs.Remove(marker);
        }
    }

    // owner is the element drawn in its own place in the tree, which a
    // partial redraw may then skip by its retained bounds.
    private static void DrawShape(
        DrawingCanvas canvas, IPath? path, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx, bool strokeOnly = false,
        XElement? owner = null)
    {
        if (path is null)
        {
            return;
        }

        // visibility:hidden suppresses this element's own geometry.
        if (!style.Visible)
        {
            return;
        }

        // A miter join reaches at most miterlimit half stroke widths from the outline.
        if (ctx.Cull is { } cull)
        {
            var reach = Pad(TransformBounds(path.Bounds, transform),
                (float)Math.Max(4, style.StrokeMiterLimit) * style.StrokeWidth * (style.NonScalingStroke ? ctx.HostScale : DeviceScale(transform)) / 2f);
            Retain(owner, reach, style, ctx);
            if (!Pad(reach, 2f).IntersectsWith(cull))
            {
                return;
            }
        }

        bool hasFillRef = style.FillRef is not null;

        void PaintFill()
        {
            if (!strokeOnly && hasFillRef)
            {
                var refId = style.FillRef!;
                if (ctx.PaintServers.TryGetValue(refId, out var server))
                {
                    string serverName = server.Name.LocalName;
                    if (serverName.Equals("pattern", StringComparison.OrdinalIgnoreCase))
                    {
                        FillWithPattern(canvas, path, server, style, transform, ctx);
                    }
                    else if (serverName.Equals("linearGradient", StringComparison.OrdinalIgnoreCase)
                          || serverName.Equals("radialGradient", StringComparison.OrdinalIgnoreCase))
                    {
                        FillWithGradient(canvas, path, server, style, transform, ctx);
                    }
                    // else: unsupported server type — check for fallback below
                }
                else if (style.FillFallback is { } fallback)
                {
                    // url(#missing) fallback: paint the fallback color.
                    var fc = ApplyAlpha(fallback, style.FillOpacity * style.Opacity);
                    if (fc is not null)
                    {
                        SaveClipped(canvas, new DrawingOptions
                        {
                            Transform = To4x4(transform),
                            IntersectionRule = style.FillEvenOdd ? IntersectionRule.EvenOdd : IntersectionRule.NonZero,
                        }, style, ctx);
                        canvas.Fill(Brushes.Solid(fc.Value), path);
                        canvas.Restore();
                    }
                }
                // no fallback → paint nothing (consistent with original behaviour)
            }

            // When a fill reference is present (resolved above or not), it replaces
            // the solid fill — an unresolved reference with no fallback paints nothing.
            var fill = strokeOnly || hasFillRef ? null : style.EffectiveFill();
            if (fill is { } fc2)
            {
                SaveClipped(canvas, new DrawingOptions
                {
                    Transform = To4x4(transform),
                    IntersectionRule = style.FillEvenOdd ? IntersectionRule.EvenOdd : IntersectionRule.NonZero,
                }, style, ctx);
                canvas.Fill(Brushes.Solid(fc2), path);
                canvas.Restore();
            }
        }

        void PaintStroke()
        {
            // Stroke: respect stroke ref too (gradient/pattern strokes).
            if (style.StrokeRef is not null)
            {
                var refId = style.StrokeRef!;
                if (ctx.PaintServers.TryGetValue(refId, out var server) && style.StrokeWidth > 0)
                {
                    string serverName = server.Name.LocalName;
                    if (serverName.Equals("linearGradient", StringComparison.OrdinalIgnoreCase)
                     || serverName.Equals("radialGradient", StringComparison.OrdinalIgnoreCase))
                    {
                        StrokeWithGradient(canvas, path, server, style, transform, ctx);
                    }
                }
            }
            else
            {
                var stroke = style.EffectiveStroke();
                if (stroke is { } sc && style.StrokeWidth > 0 && style.NonScalingStroke)
                {
                    // The outline moves to device space, where the width is host units at the device scale.
                    var hostStyle = style.Clone();
                    hostStyle.StrokeWidth = style.StrokeWidth * ctx.HostScale;
                    SaveClipped(canvas, new DrawingOptions(), style, ctx);
                    canvas.Draw(BuildPen(sc, hostStyle), path.Transform(To4x4(transform)));
                    canvas.Restore();
                }
                else if (stroke is { } sc2 && style.StrokeWidth > 0)
                {
                    var pen = BuildPen(sc2, style);
                    SaveClipped(canvas, new DrawingOptions { Transform = To4x4(transform) }, style, ctx);
                    canvas.Draw(pen, path);
                    canvas.Restore();
                }
            }
        }

        // paint-order: default is fill then stroke; 'stroke' reverses it.
        if (style.PaintOrderStrokeFirst)
        {
            PaintStroke();
            PaintFill();
        }
        else
        {
            PaintFill();
            PaintStroke();
        }
    }

    /// <summary>
    /// Build a dashed pen from a solid color and SVG stroke style properties.
    /// Returns a <see cref="PatternPen"/> when a dash array is set, otherwise
    /// a plain <see cref="SolidPen"/>.
    /// </summary>
    private static Pen BuildPen(Color color, SvgStyle style)
    {
        var strokeOpts = new StrokeOptions
        {
            LineCap = style.StrokeLineCap,
            LineJoin = style.StrokeLineJoin,
            MiterLimit = style.StrokeMiterLimit,
        };

        // ImageSharp reads a pen pattern in multiples of the stroke width.
        if (style.StrokeDashArray is { Length: > 0 } dashes && DashPattern(dashes, style.StrokeDashOffset) is var (pattern, offset))
        {
            float w = style.StrokeWidth > 0 ? style.StrokeWidth : 1f;
            for (int i = 0; i < pattern.Length; i++)
            {
                pattern[i] = Math.Max(0.001f, pattern[i]) / w;
            }

            return new PatternPen(new PenOptions(color, style.StrokeWidth, pattern, offset / w) { StrokeOptions = strokeOpts });
        }

        return new SolidPen(new PenOptions(color, style.StrokeWidth) { StrokeOptions = strokeOpts });
    }

    /// <summary>
    /// [Spec] SVG 2 §13.5.6: the dash lengths in user units, repeated once when
    /// odd in count, and the offset into them, wrapped into one period. Null
    /// when every length is zero, which strokes solid.
    /// </summary>
    internal static (float[] Lengths, float Offset)? DashPattern(float[] dashes, float offset)
    {
        var lengths = dashes.Length % 2 == 0 ? dashes.ToArray() : [.. dashes, .. dashes];
        var total = 0f;
        foreach (var d in lengths)
        {
            total += d;
        }

        if (!(total > 0))
        {
            return null;
        }

        var into = float.IsFinite(offset) ? offset % total : 0;
        return (lengths, into < 0 ? into + total : into);
    }

    /// <summary>
    /// Paint <paramref name="path"/> with an SVG <c>&lt;pattern&gt;</c> paint
    /// server: rasterize one pattern tile, then tile it across the shape with an
    /// <see cref="ImageBrush"/> (which repeats the source image and is clipped to
    /// the fill path). Only the common <c>patternUnits="userSpaceOnUse"</c> form
    /// with a numeric tile <c>width</c>/<c>height</c> is supported; anything else
    /// leaves the fill unpainted rather than guessing.
    /// </summary>
    private static void FillWithPattern(
        DrawingCanvas canvas, IPath path, XElement pattern, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        // Guard against recursive <pattern> references overflowing the stack.
        if (ctx.RefDepth >= MaxRefDepth)
        {
            return;
        }

        // patternUnits: userSpaceOnUse uses the value as-is; objectBoundingBox
        // (the default) treats width/height/x/y as fractions of the shape's
        // bounding box. patternContentUnits is left at its userSpaceOnUse default.
        var units = Attr(pattern, "patternUnits") ?? "objectBoundingBox";
        bool obb = units.Equals("objectBoundingBox", StringComparison.OrdinalIgnoreCase);

        RectangleF bbox = obb ? GetPathBounds(path) : default;
        float? tileW = ParseLength(Attr(pattern, "width"));
        float? tileH = ParseLength(Attr(pattern, "height"));
        if (tileW is not > 0 || tileH is not > 0)
        {
            return;
        }

        if (obb)
        {
            tileW *= bbox.Width;
            tileH *= bbox.Height;
        }

        // Device scale of this shape (x-axis length of its transform). The tile
        // is rasterized at that resolution so it stays crisp when the shape is
        // scaled by the viewport transform.
        float scale = MathF.Sqrt(transform.M11 * transform.M11 + transform.M12 * transform.M12);
        if (scale <= 0)
        {
            scale = 1f;
        }

        int tilePxW = Math.Clamp((int)MathF.Ceiling(tileW.Value * scale), 1, MaxTileDimension);
        int tilePxH = Math.Clamp((int)MathF.Ceiling(tileH.Value * scale), 1, MaxTileDimension);

        float patternX = ParseLength(Attr(pattern, "x")) ?? 0;
        float patternY = ParseLength(Attr(pattern, "y")) ?? 0;
        if (obb)
        {
            patternX = bbox.X + patternX * bbox.Width;
            patternY = bbox.Y + patternY * bbox.Height;
        }

        // Map pattern content (userSpaceOnUse) into tile pixels: shift the tile
        // origin to (0,0), then scale to device resolution.
        var tileTransform =
            Matrix3x2.CreateTranslation(-patternX, -patternY) * Matrix3x2.CreateScale(scale);
        var contentStyle = new SvgStyle { CurrentColor = style.CurrentColor };

        // The brush samples this tile when the outer canvas timeline executes
        // (after this method returns), so it must outlive the call — stage it for
        // disposal once DecodeText finishes rendering.
        var tile = new Image<Rgba32>(tilePxW, tilePxH, new Rgba32(0, 0, 0, 0));
        ctx.Pending.Add(tile);

        // Cycle guard: a pattern whose content references itself is skipped.
        if (!ctx.ActiveRefs.Add(pattern))
        {
            return;
        }

        ctx.RefDepth++;
        try
        {
            tile.Mutate(c => c.Paint(tileCanvas =>
            {
                foreach (var child in pattern.Elements())
                {
                    ctx.Indirect++;
                    try
                    {
                        RenderElement(tileCanvas, child, contentStyle, tileTransform, ctx);
                    }
                    finally
                    {
                        ctx.Indirect--;
                    }
                }
            }));
        }
        finally
        {
            ctx.RefDepth--;
            ctx.ActiveRefs.Remove(pattern);
        }

        // Fill the shape (mapped to device space) with the repeating tile. The
        // path itself clips the brush to the shape; ImageBrush wraps the tile to
        // cover the region.
        var devicePath = path.Transform(To4x4(transform));
        SaveClipped(canvas, new DrawingOptions
        {
            IntersectionRule = style.FillEvenOdd ? IntersectionRule.EvenOdd : IntersectionRule.NonZero,
        }, style, ctx);
        canvas.Fill(new ImageBrush<Rgba32>(tile), devicePath);
        canvas.Restore();
    }

    /// <summary>
    /// Paint <paramref name="path"/> with an SVG gradient paint server
    /// (<c>&lt;linearGradient&gt;</c> or <c>&lt;radialGradient&gt;</c>).
    /// Supports <c>gradientUnits</c> (objectBoundingBox default +
    /// userSpaceOnUse), <c>gradientTransform</c>, <c>spreadMethod</c>
    /// (pad/reflect/repeat), stop color/offset/opacity, and
    /// <c>xlink:href</c>/<c>href</c> stop inheritance. SVG 1.1 §13.
    /// </summary>
    private static void FillWithGradient(
        DrawingCanvas canvas, IPath path, XElement gradEl, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        var brush = BuildGradientBrush(gradEl, path, transform, ctx, forFill: true);
        if (brush is null)
        {
            return;
        }

        var devicePath = path.Transform(To4x4(transform));
        SaveClipped(canvas, new DrawingOptions
        {
            IntersectionRule = style.FillEvenOdd ? IntersectionRule.EvenOdd : IntersectionRule.NonZero,
        }, style, ctx);
        canvas.Fill(brush, devicePath);
        canvas.Restore();
    }

    /// <summary>Stroke <paramref name="path"/> with a gradient paint server.</summary>
    private static void StrokeWithGradient(
        DrawingCanvas canvas, IPath path, XElement gradEl, SvgStyle style, Matrix3x2 transform, SvgRenderContext ctx)
    {
        var brush = BuildGradientBrush(gradEl, path, transform, ctx, forFill: false);
        if (brush is null)
        {
            return;
        }

        // PenOptions(Brush, width, pattern) is the only brush-accepting ctor;
        // pass an empty pattern array for a solid gradient stroke.
        var opts = new PenOptions(brush, style.StrokeWidth, [])
        {
            StrokeOptions = new StrokeOptions
            {
                LineCap = style.StrokeLineCap,
                LineJoin = style.StrokeLineJoin,
                MiterLimit = style.StrokeMiterLimit,
            },
        };
        var pen = new SolidPen(opts);
        SaveClipped(canvas, new DrawingOptions { Transform = To4x4(transform) }, style, ctx);
        canvas.Draw(pen, path);
        canvas.Restore();
    }

    /// <summary>
    /// Build an ImageSharp gradient brush from a <c>&lt;linearGradient&gt;</c>
    /// or <c>&lt;radialGradient&gt;</c> element.
    /// </summary>
    private static Brush? BuildGradientBrush(
        XElement gradEl, IPath path, Matrix3x2 transform, SvgRenderContext ctx, bool forFill)
    {
        // Resolve stop inheritance: xlink:href/href can point to another gradient
        // whose stops are inherited when this element defines none of its own.
        var stopsEl = ResolveGradientRef(gradEl, ctx);
        var stops = CollectGradientStops(stopsEl);
        if (stops.Length < 1)
        {
            return null;
        }

        if (stops.Length == 1)
        {
            // Degenerate gradient: treat as solid.
            stops = [stops[0], stops[0]];
        }

        var repetition = ParseSpreadMethod(GAttr(gradEl, "spreadMethod", ctx));

        // gradientUnits: objectBoundingBox (default) measures coordinates
        // as fractions of the element's bounding box; userSpaceOnUse
        // measures in the current user coordinate system.
        var units = GAttr(gradEl, "gradientUnits", ctx) ?? "objectBoundingBox";
        bool obb = units.Equals("objectBoundingBox", StringComparison.OrdinalIgnoreCase);

        // gradientTransform: an additional user-space transform for the gradient
        // coordinate system. We compose it onto the element transform.
        var gradTransform = SvgElementTransform.About(SvgElementTransform.ParseAttribute(GAttr(gradEl, "gradientTransform", ctx)), 0, 0);

        // Compute the element bounding box in user space (before element transform).
        RectangleF bbox = GetPathBounds(path);

        string localName = gradEl.Name.LocalName;

        if (localName.Equals("linearGradient", StringComparison.OrdinalIgnoreCase))
        {
            // SVG 1.1 §13.4.2 defaults: x1=0% y1=0% x2=100% y2=0%
            float x1 = ParseGradCoord(GAttr(gradEl, "x1", ctx), obb, bbox.X, bbox.Width) ?? (obb ? bbox.X : 0);
            float y1 = ParseGradCoord(GAttr(gradEl, "y1", ctx), obb, bbox.Y, bbox.Height) ?? (obb ? bbox.Y : 0);
            float x2 = ParseGradCoord(GAttr(gradEl, "x2", ctx), obb, bbox.X, bbox.Width) ?? (obb ? bbox.X + bbox.Width : bbox.Width);
            float y2 = ParseGradCoord(GAttr(gradEl, "y2", ctx), obb, bbox.Y, bbox.Height) ?? (obb ? bbox.Y : 0);

            // Map the gradient vector into device space. The caller fills a
            // device-space path (path.Transform(transform)) but ImageSharp brushes
            // use absolute coordinates, so the brush must share that space:
            // apply gradientTransform first (the gradient's own coordinate map),
            // then the element CTM. Without this, any element under a group
            // transform (e.g. an Inkscape `scale(0.1,-0.1)` export) draws the gradient
            // line far outside the shape and the whole fill clamps to one stop.
            var toDevice = gradTransform * transform;
            var p1 = Vector2.Transform(new Vector2(x1, y1), toDevice);
            var p2 = Vector2.Transform(new Vector2(x2, y2), toDevice);
            x1 = p1.X; y1 = p1.Y; x2 = p2.X; y2 = p2.Y;

            if (MathF.Abs(x2 - x1) < 0.001f && MathF.Abs(y2 - y1) < 0.001f)
            {
                // Degenerate (zero-length) gradient: use last stop color.
                return Brushes.Solid(stops[^1].Color);
            }

            return new LinearGradientBrush(new PointF(x1, y1), new PointF(x2, y2), repetition, stops);
        }

        if (localName.Equals("radialGradient", StringComparison.OrdinalIgnoreCase))
        {
            // SVG 1.1 §13.4.3 defaults: cx=50% cy=50% r=50% fx=cx fy=cy
            float cx = ParseGradCoord(GAttr(gradEl, "cx", ctx), obb, bbox.X, bbox.Width) ?? (obb ? bbox.X + bbox.Width * 0.5f : bbox.X + bbox.Width * 0.5f);
            float cy = ParseGradCoord(GAttr(gradEl, "cy", ctx), obb, bbox.Y, bbox.Height) ?? (obb ? bbox.Y + bbox.Height * 0.5f : bbox.Y + bbox.Height * 0.5f);
            float r = ParseGradCoordAbs(GAttr(gradEl, "r", ctx), obb, MathF.Sqrt(bbox.Width * bbox.Width + bbox.Height * bbox.Height) * 0.5f)
                      ?? (obb ? MathF.Min(bbox.Width, bbox.Height) * 0.5f : MathF.Min(bbox.Width, bbox.Height) * 0.5f);

            // Map the gradient center/radius into device space (gradientTransform
            // then the element CTM) so the brush shares the device-space path's
            // coordinate system — see the linearGradient note above.
            var toDevice = gradTransform * transform;
            var pc = Vector2.Transform(new Vector2(cx, cy), toDevice);
            cx = pc.X; cy = pc.Y;
            // Scale r by the combined transform's scale factor.
            float rs = MathF.Sqrt(toDevice.M11 * toDevice.M11 + toDevice.M12 * toDevice.M12);
            if (rs > 0)
            {
                r *= rs;
            }

            if (r <= 0)
            {
                return Brushes.Solid(stops[^1].Color);
            }

            return new RadialGradientBrush(new PointF(cx, cy), r, repetition, stops);
        }

        return null;
    }

    /// <summary>
    /// Resolve a gradient's <c>xlink:href</c>/<c>href</c> stop-inheritance
    /// chain: if the given element has no <c>&lt;stop&gt;</c> children, follow
    /// the reference to find stops. Cycles are broken after 10 hops.
    /// </summary>
    private static XElement ResolveGradientRef(XElement gradEl, SvgRenderContext ctx)
    {
        int guard = 0;
        var current = gradEl;
        while (guard++ < 10)
        {
            bool hasStops = current.Elements()
                .Any(e => e.Name.LocalName.Equals("stop", StringComparison.OrdinalIgnoreCase));
            if (hasStops)
            {
                return current;
            }

            var href = Attr(current, "href") ?? Attr(current, "xlink:href");
            if (href is null || !href.StartsWith('#'))
            {
                break;
            }

            var refId = href[1..].Trim();
            if (refId.Length == 0 || !ctx.PaintServers.TryGetValue(refId, out var refEl))
            {
                break;
            }

            current = refEl;
        }
        return current;
    }

    /// <summary>
    /// Collect <c>&lt;stop&gt;</c> children from a gradient element into
    /// ImageSharp <see cref="ColorStop"/> values. Handles stop-color and
    /// stop-opacity (as presentation attributes and via style="…").
    /// </summary>
    /// <summary>
    /// Resolve a gradient attribute through the <c>xlink:href</c>/<c>href</c>
    /// inheritance chain: a referencing gradient inherits geometry attributes
    /// (gradientUnits, gradientTransform, spreadMethod, x1/y1/x2/y2, cx/cy/r/fx/fy)
    /// it does not set itself from the gradient it points at. SVG 1.1 §13.2.3.
    /// Cycles are broken after 10 hops.
    /// </summary>
    private static string? GAttr(XElement gradEl, string name, SvgRenderContext ctx)
    {
        int guard = 0;
        var current = gradEl;
        while (guard++ < 10)
        {
            var v = Attr(current, name);
            if (v is not null)
            {
                return v;
            }

            var href = Attr(current, "href") ?? Attr(current, "xlink:href");
            if (href is null || !href.StartsWith('#'))
            {
                break;
            }

            var refId = href[1..].Trim();
            if (refId.Length == 0 || !ctx.PaintServers.TryGetValue(refId, out var refEl))
            {
                break;
            }

            current = refEl;
        }
        return null;
    }

    private static ColorStop[] CollectGradientStops(XElement gradEl)
    {
        var result = new List<ColorStop>();
        float? prevOffset = null;
        foreach (var stopEl in gradEl.Elements()
                    .Where(e => e.Name.LocalName.Equals("stop", StringComparison.OrdinalIgnoreCase)))
        {
            // Offset: a number [0,1] or percentage.
            float offset = 0f;
            var offsetStr = Attr(stopEl, "offset");
            if (offsetStr is not null)
            {
                var trimmed = offsetStr.Trim();
                if (trimmed.EndsWith('%')
                    && float.TryParse(trimmed[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                {
                    offset = Math.Clamp(pct / 100f, 0f, 1f);
                }
                else if (float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var raw))
                {
                    offset = Math.Clamp(raw, 0f, 1f);
                }
            }
            // Offsets must be non-decreasing (SVG 1.1 §13.2.4).
            if (prevOffset.HasValue && offset < prevOffset.Value)
            {
                offset = prevOffset.Value;
            }

            prevOffset = offset;

            // stop-color / stop-opacity live in style="" or as presentation attrs.
            // Build a minimal style and apply both.
            Color stopColor = Color.Black;
            float stopOpacity = 1f;

            // Parse stop-color from style or attribute.
            string? stopColorStr = null;
            string? stopOpacityStr = null;
            var styleStr = Attr(stopEl, "style");
            if (styleStr is not null)
            {
                foreach (var decl in styleStr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    int colon = decl.IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }

                    var prop = decl[..colon].Trim();
                    var val = decl[(colon + 1)..].Trim();
                    if (prop.Equals("stop-color", StringComparison.OrdinalIgnoreCase))
                    {
                        stopColorStr = val;
                    }
                    else if (prop.Equals("stop-opacity", StringComparison.OrdinalIgnoreCase))
                    {
                        stopOpacityStr = val;
                    }
                }
            }
            stopColorStr ??= Attr(stopEl, "stop-color");
            stopOpacityStr ??= Attr(stopEl, "stop-opacity");

            if (stopColorStr is not null && SvgColor.TryParse(stopColorStr, Color.Black, out var sc, out var scNone))
            {
                stopColor = scNone ? Color.Transparent : sc;
            }

            if (stopOpacityStr is not null
                && float.TryParse(stopOpacityStr.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var so))
            {
                stopOpacity = Math.Clamp(so, 0f, 1f);
            }

            // Fold stop-opacity into the alpha channel.
            var px = stopColor.ToPixel<Rgba32>();
            px.A = (byte)Math.Clamp((int)Math.Round(px.A / 255f * stopOpacity * 255f), 0, 255);
            result.Add(new ColorStop(offset, Color.FromPixel(px)));
        }
        return result.ToArray();
    }

    /// <summary>
    /// Parse a gradient coordinate value. In <c>objectBoundingBox</c> mode,
    /// pure numbers and percentages are fractions mapped onto
    /// <c>origin + fraction * size</c>. In <c>userSpaceOnUse</c> mode the
    /// value is a plain user-unit length.
    /// </summary>
    private static float? ParseGradCoord(string? v, bool obb, float origin, float size)
    {
        if (string.IsNullOrWhiteSpace(v))
        {
            return null;
        }

        var t = v.Trim();
        if (t.EndsWith('%')
            && float.TryParse(t[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
        {
            float fraction = pct / 100f;
            return obb ? origin + fraction * size : fraction * size;
        }
        if (float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var raw))
        {
            return obb ? origin + raw * size : raw;
        }
        return null;
    }

    /// <summary>
    /// Like <see cref="ParseGradCoord"/> but for radii: in objectBoundingBox mode
    /// a pure number/percentage is a fraction of the <c>refLength</c> (not offset
    /// by an origin).
    /// </summary>
    private static float? ParseGradCoordAbs(string? v, bool obb, float refLength)
    {
        if (string.IsNullOrWhiteSpace(v))
        {
            return null;
        }

        var t = v.Trim();
        if (t.EndsWith('%')
            && float.TryParse(t[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
        {
            return obb ? pct / 100f * refLength : pct / 100f * refLength;
        }

        if (float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var raw))
        {
            return obb ? raw * refLength : raw;
        }

        return null;
    }

    private static GradientRepetitionMode ParseSpreadMethod(string? v)
    {
        if (v is null)
        {
            return GradientRepetitionMode.None;
        }

        return v.Trim().ToLowerInvariant() switch
        {
            "repeat" => GradientRepetitionMode.Repeat,
            "reflect" => GradientRepetitionMode.Reflect,
            _ => GradientRepetitionMode.None,    // "pad" (default) → None
        };
    }

    /// <summary>
    /// Compute the bounding box of a path in its own user coordinate system
    /// (before any element transform). Uses <see cref="IPath.Bounds"/> which
    /// returns the axis-aligned bounding rectangle.
    /// </summary>
    private static RectangleF GetPathBounds(IPath path)
    {
        var b = path.Bounds;
        // Ensure non-zero extents so gradient coordinates don't divide by zero.
        float w = b.Width <= 0 ? 1f : b.Width;
        float h = b.Height <= 0 ? 1f : b.Height;
        return new RectangleF(b.Left, b.Top, w, h);
    }

    // --- shape builders ------------------------------------------------------

    private static IPath? BuildRect(XElement el, Vector2 viewport)
    {
        // x/width resolve percentages against the viewport width, y/height
        // against its height (e.g. a full-bleed `<rect width='100%' height='100%'>`).
        float x = ParseLengthPct(Attr(el, "x"), viewport.X) ?? 0;
        float y = ParseLengthPct(Attr(el, "y"), viewport.Y) ?? 0;
        float w = ParseLengthPct(Attr(el, "width"), viewport.X) ?? 0;
        float h = ParseLengthPct(Attr(el, "height"), viewport.Y) ?? 0;
        if (w <= 0 || h <= 0)
        {
            return null;
        }

        float? rxRaw = ParseLength(Attr(el, "rx"));
        float? ryRaw = ParseLength(Attr(el, "ry"));
        float rx = MathF.Min(rxRaw ?? ryRaw ?? 0, w / 2f);
        float ry = MathF.Min(ryRaw ?? rxRaw ?? 0, h / 2f);

        if (rx > 0 || ry > 0)
        {
            // Ensure both radii are non-zero (SVG 1.1 §9.2: if one is given the
            // other defaults to it, already handled by the ?? above).
            if (rx <= 0)
            {
                rx = ry;
            }

            if (ry <= 0)
            {
                ry = rx;
            }

            return RoundedRectDistinct(x, y, w, h, rx, ry);
        }

        return new RectanglePolygon(x, y, w, h);
    }

    /// <summary>
    /// Trace a rounded rect with distinct horizontal (<paramref name="rx"/>) and
    /// vertical (<paramref name="ry"/>) corner radii as cubic Bézier arcs.
    /// k = 0.5523 approximates a 90° arc (SVG 1.1 §9.2).
    /// </summary>
    private static IPath RoundedRectDistinct(float x, float y, float w, float h, float rx, float ry)
    {
        const float k = 0.5522847498f;
        var pb = new PathBuilder();
        pb.MoveTo(new PointF(x + rx, y));
        pb.LineTo(new PointF(x + w - rx, y));
        pb.AddCubicBezier(new PointF(x + w - rx, y), new PointF(x + w - rx + rx * k, y), new PointF(x + w, y + ry - ry * k), new PointF(x + w, y + ry));
        pb.LineTo(new PointF(x + w, y + h - ry));
        pb.AddCubicBezier(new PointF(x + w, y + h - ry), new PointF(x + w, y + h - ry + ry * k), new PointF(x + w - rx + rx * k, y + h), new PointF(x + w - rx, y + h));
        pb.LineTo(new PointF(x + rx, y + h));
        pb.AddCubicBezier(new PointF(x + rx, y + h), new PointF(x + rx - rx * k, y + h), new PointF(x, y + h - ry + ry * k), new PointF(x, y + h - ry));
        pb.LineTo(new PointF(x, y + ry));
        pb.AddCubicBezier(new PointF(x, y + ry), new PointF(x, y + ry - ry * k), new PointF(x + rx - rx * k, y), new PointF(x + rx, y));
        pb.CloseFigure();
        return pb.Build();
    }

    private static EllipsePolygon? BuildCircle(XElement el, Vector2 viewport)
    {
        float cx = ParseLengthPct(Attr(el, "cx"), viewport.X) ?? 0;
        float cy = ParseLengthPct(Attr(el, "cy"), viewport.Y) ?? 0;
        // SVG 1.1 §10.4: r percentage resolved against sqrt((vw²+vh²)/2)
        float vpDiag = MathF.Sqrt((viewport.X * viewport.X + viewport.Y * viewport.Y) / 2f);
        float r = ParseLengthPct(Attr(el, "r"), vpDiag) ?? 0;
        // EllipsePolygon takes full width/height (diameters), so pass 2*r.
        return r <= 0 ? null : new EllipsePolygon(cx, cy, 2f * r, 2f * r);
    }

    private static EllipsePolygon? BuildEllipse(XElement el, Vector2 viewport)
    {
        float cx = ParseLengthPct(Attr(el, "cx"), viewport.X) ?? 0;
        float cy = ParseLengthPct(Attr(el, "cy"), viewport.Y) ?? 0;
        float rx = ParseLengthPct(Attr(el, "rx"), viewport.X) ?? 0;
        float ry = ParseLengthPct(Attr(el, "ry"), viewport.Y) ?? 0;
        // EllipsePolygon takes full width/height (diameters), so pass 2*rx, 2*ry.
        return rx <= 0 || ry <= 0 ? null : new EllipsePolygon(cx, cy, 2f * rx, 2f * ry);
    }

    private static IPath BuildLine(XElement el, Vector2 viewport)
    {
        float x1 = ParseLengthPct(Attr(el, "x1"), viewport.X) ?? 0;
        float y1 = ParseLengthPct(Attr(el, "y1"), viewport.Y) ?? 0;
        float x2 = ParseLengthPct(Attr(el, "x2"), viewport.X) ?? 0;
        float y2 = ParseLengthPct(Attr(el, "y2"), viewport.Y) ?? 0;
        var pb = new PathBuilder();
        pb.AddLine(new PointF(x1, y1), new PointF(x2, y2));
        return pb.Build();
    }

    private static IPath? BuildPoly(XElement el, bool close)
    {
        var pts = ParsePoints(Attr(el, "points"));
        if (pts.Count < 2)
        {
            return null;
        }

        var pb = new PathBuilder();
        pb.AddLines(pts);
        if (close)
        {
            pb.CloseFigure();
        }

        return pb.Build();
    }

    private static List<PointF> ParsePoints(string? s)
    {
        var list = new List<PointF>();
        if (string.IsNullOrWhiteSpace(s))
        {
            return list;
        }

        var nums = s.Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < nums.Length; i += 2)
        {
            if (float.TryParse(nums[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                float.TryParse(nums[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            {
                list.Add(new PointF(x, y));
            }
        }
        return list;
    }

    // --- style attribute plumbing -------------------------------------------

    private static void ApplyPresentationAttributes(SvgStyle style, XElement el)
    {
        // color must be resolved before fill/stroke so currentColor sees it.
        ApplyAttr(style, el, "color");
        ApplyAttr(style, el, "fill");
        ApplyAttr(style, el, "stroke");
        ApplyAttr(style, el, "stroke-width");
        ApplyAttr(style, el, "fill-rule");
        ApplyAttr(style, el, "opacity");
        ApplyAttr(style, el, "fill-opacity");
        ApplyAttr(style, el, "stroke-opacity");
        ApplyAttr(style, el, "stroke-dasharray");
        ApplyAttr(style, el, "stroke-dashoffset");
        ApplyAttr(style, el, "stroke-linecap");
        ApplyAttr(style, el, "stroke-linejoin");
        ApplyAttr(style, el, "stroke-miterlimit");
        ApplyAttr(style, el, "display");
        ApplyAttr(style, el, "visibility");
        ApplyAttr(style, el, "paint-order");
        ApplyAttr(style, el, "mix-blend-mode");
        ApplyAttr(style, el, "marker-start");
        ApplyAttr(style, el, "marker-mid");
        ApplyAttr(style, el, "marker-end");
        ApplyAttr(style, el, "marker");
    }

    private static void ApplyAttr(SvgStyle style, XElement el, string name)
    {
        var v = Attr(el, name);
        if (v is not null)
        {
            style.ApplyDeclaration(name, v);
        }
    }

    private static void CollectStyles(XElement el, SvgStyleSheet sheet)
    {
        foreach (var styleEl in el.Descendants().Where(e => e.Name.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase)))
        {
            sheet.AddCss(styleEl.Value);
        }
    }

    // --- attribute / unit helpers -------------------------------------------

    /// <summary>Read an attribute by local name, namespace-agnostic.</summary>
    private static string? Attr(XElement el, string localName)
    {
        foreach (var a in el.Attributes())
        {
            if (a.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase))
            {
                return a.Value;
            }
        }

        return null;
    }

    private static float? ParseLength(string? v)
    {
        if (string.IsNullOrWhiteSpace(v))
        {
            return null;
        }

        v = v.Trim();
        if (v.EndsWith('%'))
        {
            return null; // percentage lengths unsupported (first cut)
        }
        // Strip a trailing unit suffix (px/pt/etc.); user units == px here.
        int end = v.Length;
        while (end > 0 && char.IsLetter(v[end - 1]))
        {
            end--;
        }

        return float.TryParse(v.AsSpan(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : null;
    }

    /// <summary>
    /// Like <see cref="ParseLength"/> but resolves a percentage against
    /// <paramref name="basis"/> (e.g. a viewport extent), used for shape
    /// geometry such as <c>&lt;rect width='100%'&gt;</c>.
    /// </summary>
    private static float? ParseLengthPct(string? v, float basis)
    {
        if (string.IsNullOrWhiteSpace(v))
        {
            return null;
        }

        var t = v.Trim();
        if (t.EndsWith('%')
            && float.TryParse(t[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
        {
            return pct / 100f * basis;
        }

        return ParseLength(v);
    }

    /// <summary>
    /// Map every paint server (<c>&lt;pattern&gt;</c>, <c>&lt;linearGradient&gt;</c>,
    /// <c>&lt;radialGradient&gt;</c>) and every element with an <c>id</c> so
    /// <c>fill="url(#id)"</c> references and <c>&lt;use href="#id"&gt;</c>
    /// can find them. Scans the whole document, not just <c>&lt;defs&gt;</c>,
    /// since the id is what binds.
    /// </summary>
    private static (Dictionary<string, XElement> paintServers, Dictionary<string, XElement> elementsById)
        CollectPaintServers(XElement root)
    {
        var servers = new Dictionary<string, XElement>(StringComparer.Ordinal);
        var byId = new Dictionary<string, XElement>(StringComparer.Ordinal);

        foreach (var el in root.DescendantsAndSelf())
        {
            var id = Attr(el, "id");
            if (!string.IsNullOrEmpty(id))
            {
                byId.TryAdd(id, el);
            }

            var localName = el.Name.LocalName;
            if (localName.Equals("pattern", StringComparison.OrdinalIgnoreCase)
             || localName.Equals("linearGradient", StringComparison.OrdinalIgnoreCase)
             || localName.Equals("radialGradient", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(id))
                {
                    servers.TryAdd(id, el);
                }
            }
        }
        return (servers, byId);
    }

    /// <summary>
    /// Map a 2D affine <see cref="Matrix3x2"/> into the <see cref="Matrix4x4"/>
    /// the ImageSharp.Drawing canvas consumes (row 0/1 carry the linear part,
    /// row 3 the translation).
    /// </summary>
    private static Matrix4x4 To4x4(Matrix3x2 m) => new(
        m.M11, m.M12, 0f, 0f,
        m.M21, m.M22, 0f, 0f,
        0f, 0f, 1f, 0f,
        m.M31, m.M32, 0f, 1f);

    private static Color? ApplyAlpha(Color c, float alphaScale)
    {
        var px = c.ToPixel<Rgba32>();
        float a = px.A / 255f * Math.Clamp(alphaScale, 0f, 1f);
        if (a <= 0f)
        {
            return null;
        }

        px.A = (byte)Math.Clamp((int)Math.Round(a * 255f), 0, 255);
        return Color.FromPixel(px);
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

    /// <summary>
    /// Per-render context threaded down the element tree: the harvested
    /// <c>&lt;style&gt;</c> sheet, the paint-server registry (id → element),
    /// the id → element table for <c>&lt;use&gt;</c> resolution, and the
    /// user-space viewport size used to resolve percentage geometry.
    /// </summary>
    private sealed record SvgRenderContext(
        SvgStyleSheet Sheet,
        IReadOnlyDictionary<string, XElement> PaintServers,
        IReadOnlyDictionary<string, XElement> ElementsById,
        Vector2 Viewport)
    {
        /// <summary>Offscreen images (pattern tiles, group opacity layers) that must
        /// outlive the canvas timeline (the brush samples them lazily when the
        /// Paint scope unwinds), disposed after rendering completes.</summary>
        public List<IDisposable> Pending { get; } = [];

        /// <summary>Current <c>&lt;use&gt;</c>/<c>&lt;pattern&gt;</c> reference nesting
        /// depth. Resolution increments this and bails past <see cref="MaxRefDepth"/>
        /// so a self- or mutually-recursive reference can't overflow the stack
        /// (SVG 1.1 §5.6 / §13.3: such references are errors).</summary>
        public int RefDepth { get; set; }

        /// <summary>Referenced elements currently being expanded (by reference
        /// identity). A reference that targets an element already on this stack is
        /// a cycle and is skipped — this also bounds <i>branching</i> recursion
        /// (e.g. a group with two self-<c>&lt;use&gt;</c>s) that a depth limit
        /// alone would let blow up exponentially.</summary>
        public HashSet<XElement> ActiveRefs { get; } = [];

        /// <summary>The active <c>clip-path</c> region in device pixels, or null
        /// when nothing is clipped. Each draw intersects with it; nested clips
        /// intersect with the enclosing one.</summary>
        public IPath? ClipDevice { get; set; }

        /// <summary>Output canvas size in device pixels — the size of offscreen
        /// layers used by <c>filter</c> and <c>mask</c>.</summary>
        public int DeviceWidth { get; init; }
        public int DeviceHeight { get; init; }

        /// <summary>Device pixels per host unit, the CSS px of the outer
        /// viewport, which a non-scaling stroke's width is in.</summary>
        public float HostScale { get; init; } = 1f;

        /// <summary>In a partial redraw, the device rect outside which a
        /// shape draws nothing; null for a full draw.</summary>
        public RectangleF? Cull { get; init; }

        /// <summary>In a partial redraw, the map from root user space to the
        /// device; null for a full draw.</summary>
        public Matrix3x2? RootToDevice { get; init; }

        /// <summary>How many references deep the walk is: content drawn for a
        /// use, pattern, mask or marker rather than in its own place.</summary>
        public int Indirect { get; set; }

        /// <summary>Set when a partial redraw met content that draws outside
        /// its shape's bounds, such as a filter, mask, blend, group opacity or
        /// marker, so the redraw must be a full one.</summary>
        public bool NeedsFullDraw { get; set; }

        /// <summary>Elements whose <c>filter</c>/<c>mask</c> is mid-application,
        /// so re-entering the same element renders its raw content (no infinite
        /// loop).</summary>
        public HashSet<XElement> ActiveEffects { get; } = [];
    }

    // Keeps a shape's painted bounds in root user space for later partial
    // redraws. Only a shape that paints inside them qualifies: a non-scaling
    // stroke's reach depends on the raster scale, and markers and effects
    // reach past the outline.
    private static void Retain(XElement? owner, RectangleF device, SvgStyle style, SvgRenderContext ctx)
    {
        if (owner is null || ctx.Indirect != 0 || ctx.ActiveEffects.Count != 0 || style.NonScalingStroke
            || style.MarkerStart is not null || style.MarkerMid is not null || style.MarkerEnd is not null
            || ctx.RootToDevice is not { } rootToDevice || !Matrix3x2.Invert(rootToDevice, out var deviceToRoot))
        {
            return;
        }

        owner.RemoveAnnotations<RetainedBounds>();
        owner.AddAnnotation(new RetainedBounds(TransformBounds(device, deviceToRoot), ctx.Viewport));
    }

    /// <summary>The painted bounds of a shape in root user space, for a
    /// viewport of <see cref="Viewport"/>. Whoever changes the shape or an
    /// ancestor removes it.</summary>
    internal sealed record RetainedBounds(RectangleF Root, Vector2 Viewport);

    /// <summary>Maximum <c>&lt;use&gt;</c>/<c>&lt;pattern&gt;</c> reference nesting before
    /// resolution gives up, guarding against recursive references.</summary>
    private const int MaxRefDepth = 24;
}
