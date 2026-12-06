// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Image;
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Layout;
using Starling.Layout.Box;
using Starling.Layout.Tree;

namespace Starling.Paint.DisplayList;

public sealed partial class DisplayListBuilder
{
    // The viewport in page CSS px: the positioning area of a
    // `background-attachment: fixed` layer (CSS Backgrounds 3 §3.3).
    private Rect _fixedBackgroundArea;

    /// <summary>The border box of a background's box and its edge widths, in page CSS px.</summary>
    private readonly record struct BackgroundBoxes(Rect BorderBox, Edges Border, Edges Padding, CornerRadii Radii)
    {
        public static BackgroundBoxes Of(Box box, Rect borderBox, CornerRadii radii) => new(borderBox, box.Border, box.Padding, radii);

        /// <summary>[Spec] CSS Backgrounds 3 §3.7, §3.12: the border, padding or content box with its inner radii.</summary>
        public (Rect Rect, CornerRadii Radii) Area(BackgroundClip kind)
        {
            var (top, right, bottom, left) = kind switch
            {
                BackgroundClip.PaddingBox => (Border.Top, Border.Right, Border.Bottom, Border.Left),
                BackgroundClip.ContentBox => (Border.Top + Padding.Top, Border.Right + Padding.Right, Border.Bottom + Padding.Bottom, Border.Left + Padding.Left),
                _ => (0d, 0d, 0d, 0d),
            };
            if (top == 0 && right == 0 && bottom == 0 && left == 0)
            {
                return (BorderBox, Radii);
            }

            var rect = new Rect(
                BorderBox.X + left,
                BorderBox.Y + top,
                Math.Max(0, BorderBox.Width - left - right),
                Math.Max(0, BorderBox.Height - top - bottom));
            return (rect, Radii.IsZero ? Radii : ShrinkRadiiPerSide(Radii, top, right, bottom, left));
        }
    }

    // The bottom layer's clip: the clip list repeated to the number of
    // background-image entries, counting `none` entries too.
    private static BackgroundClip BottomLayerClip(ComputedStyle style)
    {
        var clips = CssBackground.ParseClips(style.Get(PropertyId.BackgroundClip));
        if (clips.Length == 0)
        {
            return BackgroundClip.BorderBox;
        }

        var images = CssBackground.ParseImages(style.Get(PropertyId.BackgroundImage)).Length;
        return clips[(Math.Max(images, 1) - 1) % clips.Length];
    }

    private static BackgroundClip ToBox(BackgroundOrigin origin) => origin switch
    {
        BackgroundOrigin.BorderBox => BackgroundClip.BorderBox,
        BackgroundOrigin.ContentBox => BackgroundClip.ContentBox,
        _ => BackgroundClip.PaddingBox,
    };

    /// <summary>
    /// Emits the background image layers of <paramref name="box"/>, bottom
    /// layer first so the first listed layer paints on top (CSS Backgrounds 3
    /// §3.1). <paramref name="fragment"/> limits the painting to one fragment
    /// of the box; <paramref name="canvas"/> replaces every painting area for
    /// the root background on the canvas (§3.11.1).
    /// </summary>
    private void EmitBackgroundLayers(Box box, ComputedStyle style, BackgroundBoxes boxes, Rect fragment, Rect? canvas, DisplayList list, Matrix2D current, Rect? cull, IImageResolver? images)
    {
        var layers = style.BackgroundLayers;

        // Compositing 1 §3.4.3: one blend mode per layer, the list repeated
        // like the background longhands. This is where a layer composites
        // onto the layers below it.
        var blendModes = style.Get(PropertyId.BackgroundBlendMode);
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var start = list.Items.Count;
            EmitBackgroundLayer(box, style, layers[i], boxes, fragment, canvas, list, current, cull, images);
            var mode = blendModes is CssValueList { Values.Count: > 0 } modes ? modes.Values[i % modes.Values.Count] : blendModes;
            BlendLayer(list, start, boxes.BorderBox, mode);
        }
    }

    private void EmitBackgroundLayer(Box box, ComputedStyle style, BackgroundLayer layer, BackgroundBoxes boxes, Rect fragment, Rect? canvas, DisplayList list, Matrix2D current, Rect? cull, IImageResolver? images)
    {
        // The text clip paints in its own glyph-masked pass.
        if (layer.Clip == BackgroundClip.Text && canvas is null)
        {
            return;
        }

        if (ResolveTileImage(layer.Image, images) is not var (image, intrinsic))
        {
            return;
        }

        var area = PositioningArea(box, style, layer, boxes, current);
        var tiling = BackgroundGeometry.Tile(layer, area, intrinsic ?? VectorConcreteSize(image, area));
        if (tiling is not { } tiles)
        {
            return;
        }

        var (paint, radii) = canvas is { } canvasArea ? (canvasArea, CornerRadii.None) : boxes.Area(layer.Clip);
        paint = Intersect(paint, fragment);
        if (radii.IsZero)
        {
            // A tile that does not repeat on an axis bounds the painted area,
            // which keeps the item's cull bounds tight.
            paint = Intersect(paint, new Rect(
                tiles.X.Repeats ? paint.X : tiles.X.Origin,
                tiles.Y.Repeats ? paint.Y : tiles.Y.Origin,
                tiles.X.Repeats ? paint.Width : tiles.X.Size,
                tiles.Y.Repeats ? paint.Height : tiles.Y.Size));
        }

        if (paint.Width <= 0 || paint.Height <= 0)
        {
            return;
        }

        Emit(list, new DrawBackgroundLayer(paint, radii, image, tiles), paint, current, cull);
    }

    // The tile image and its natural size in CSS px, if it has one; null
    // when the layer has nothing to paint.
    private static (BackgroundTileImage Image, (double Width, double Height)? Intrinsic)? ResolveTileImage(BackgroundImage source, IImageResolver? images)
    {
        switch (source)
        {
            case BackgroundImage.Gradient { Value.IsPaintable: true } gradient:
                return (new BackgroundTileImage.Gradient(gradient.Value), null);
            case BackgroundImage.Url url when images is not null
                && images.TryResolveUrl(url.Value, out var resolved):
                switch (resolved)
                {
                    case DecodedImage { Width: > 0, Height: > 0 } decoded:
                        // [Spec] CSS Images 4 §2.2: an image-set() candidate's
                        // resolution divides its natural size.
                        return (new BackgroundTileImage.Raster(decoded), (decoded.IntrinsicWidth / url.Resolution, decoded.IntrinsicHeight / url.Resolution));
                    case VectorImage vector when vector.Natural is { Width: { } w, Height: { } h }:
                        return (new BackgroundTileImage.Vector(vector), (w / url.Resolution, h / url.Resolution));
                    case VectorImage vector:
                        return (new BackgroundTileImage.Vector(vector), null);
                    default:
                        return null;
                }
            case BackgroundImage.ImageSet set:
                var chosen = images is null
                    ? CssBackground.SelectImageSetOption(set.Options, deviceScale: 1, isTypeSupported: static _ => true)
                    : images.SelectImageSetOption(set.Options);
                return chosen is null or BackgroundImage.ImageSet ? null : ResolveTileImage(chosen, images);
            default:
                return null;
        }
    }

    /// <summary>
    /// [Spec] CSS Backgrounds 3 §3.9: a vector image without a natural size
    /// sizes against the positioning area as its default object size, so a
    /// ratio alone fits it with <c>contain</c>. Null for other images.
    /// </summary>
    private static (double Width, double Height)? VectorConcreteSize(BackgroundTileImage image, Rect area)
        => image is BackgroundTileImage.Vector { Source: var vector } && vector.Natural.Ratio is not null
            ? vector.ConcreteSize(area.Width, area.Height)
            : null;

    /// <summary>[Spec] CSS Backgrounds 3 §3.3, §3.7: the area that position and size resolve against.</summary>
    private Rect PositioningArea(Box box, ComputedStyle style, BackgroundLayer layer, BackgroundBoxes boxes, Matrix2D current)
    {
        switch (layer.Attachment)
        {
            // Chrome and Firefox treat a fixed background under a transform as scroll.
            case BackgroundAttachment.Fixed when current is { A: 1, B: 0, C: 0, D: 1 }:
                return new Rect(_fixedBackgroundArea.X - current.E, _fixedBackgroundArea.Y - current.F, _fixedBackgroundArea.Width, _fixedBackgroundArea.Height);

            case BackgroundAttachment.Local when box.Element is { } element && ScrollsOverflow(style):
                {
                    // The background scrolls with the content and spans the
                    // scrollable overflow area.
                    var (area, _) = boxes.Area(ToBox(layer.Origin));
                    var (scrollX, scrollY) = _scrollOffsets?.Invoke(element) ?? (0, 0);
                    var extraWidth = 0d;
                    var extraHeight = 0d;
                    if (box.ScrollExtentValid)
                    {
                        extraWidth = Math.Max(0, box.ScrollExtentRight - (box.Frame.Width - box.Border.Right));
                        extraHeight = Math.Max(0, box.ScrollExtentBottom - (box.Frame.Height - box.Border.Bottom));
                    }

                    return new Rect(area.X - scrollX, area.Y - scrollY, area.Width + extraWidth, area.Height + extraHeight);
                }

            default:
                return boxes.Area(ToBox(layer.Origin)).Rect;
        }
    }

    private static Rect Intersect(Rect a, Rect b)
    {
        var left = Math.Max(a.X, b.X);
        var top = Math.Max(a.Y, b.Y);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }
}
