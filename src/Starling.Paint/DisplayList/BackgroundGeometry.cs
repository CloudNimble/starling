// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Values;
using Starling.Layout;

namespace Starling.Paint.DisplayList;

/// <summary>
/// The size, position and tiling of one background layer inside its
/// positioning area (CSS Backgrounds 3 §3.6–§3.9).
/// </summary>
internal static class BackgroundGeometry
{
    /// <summary>
    /// The tiles of <paramref name="layer"/> in <paramref name="area"/>, the
    /// positioning area in page CSS px. <paramref name="intrinsic"/> is the
    /// image's natural size in CSS px, or null for an image without one, such
    /// as a gradient. Returns null when the tile has no area.
    /// </summary>
    public static BackgroundTiling? Tile(BackgroundLayer layer, Rect area, (double Width, double Height)? intrinsic)
    {
        var (width, height) = Size(layer.Size, layer.Repeat, area.Width, area.Height, intrinsic);
        if (!(width > 0) || !(height > 0) || double.IsInfinity(width) || double.IsInfinity(height))
        {
            return null;
        }

        var x = area.X + layer.Position.X.Resolve(area.Width, width);
        var y = area.Y + layer.Position.Y.Resolve(area.Height, height);
        return new BackgroundTiling(
            Axis(layer.Repeat.X, x, width, area.X, area.Width),
            Axis(layer.Repeat.Y, y, height, area.Y, area.Height));
    }

    /// <summary>
    /// [Spec] CSS Backgrounds 3 §3.9: the used tile size, including the
    /// <c>round</c> adjustment that fits a whole number of tiles.
    /// </summary>
    public static (double Width, double Height) Size(BackgroundSize size, BackgroundRepeat repeat, double areaWidth, double areaHeight, (double Width, double Height)? intrinsic)
    {
        double? ratio = intrinsic is { Width: > 0, Height: > 0 } natural ? natural.Width / natural.Height : null;
        double width, height;
        var widthAuto = false;
        var heightAuto = false;
        switch (size)
        {
            case BackgroundSize.Cover or BackgroundSize.Contain:
                if (ratio is null)
                {
                    (width, height) = (areaWidth, areaHeight);
                    break;
                }

                var (nw, nh) = intrinsic!.Value;
                var scale = size is BackgroundSize.Cover
                    ? Math.Max(areaWidth / nw, areaHeight / nh)
                    : Math.Min(areaWidth / nw, areaHeight / nh);
                (width, height) = (nw * scale, nh * scale);
                break;

            case BackgroundSize.Explicit(var w, var h):
                widthAuto = w.IsAuto;
                heightAuto = h.IsAuto;
                var specifiedWidth = w.Length?.Resolve(areaWidth);
                var specifiedHeight = h.Length?.Resolve(areaHeight);
                (width, height) = (specifiedWidth, specifiedHeight) switch
                {
                    ({ } sw, { } sh) => (sw, sh),
                    ({ } sw, null) => (sw, ratio is { } r ? sw / r : intrinsic?.Height ?? areaHeight),
                    (null, { } sh) => (ratio is { } r ? sh * r : intrinsic?.Width ?? areaWidth, sh),
                    _ => intrinsic ?? (areaWidth, areaHeight),
                };
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(size), size, null);
        }

        var roundX = repeat.X == BackgroundRepeatStyle.Round && width > 0 && areaWidth > 0;
        var roundY = repeat.Y == BackgroundRepeatStyle.Round && height > 0 && areaHeight > 0;
        var roundedWidth = roundX ? areaWidth / Math.Max(1, Math.Round(areaWidth / width)) : width;
        var roundedHeight = roundY ? areaHeight / Math.Max(1, Math.Round(areaHeight / height)) : height;

        // A round axis rescales an auto other axis to keep the aspect ratio.
        if (roundX && !roundY && heightAuto)
        {
            roundedHeight = height * roundedWidth / width;
        }
        else if (roundY && !roundX && widthAuto)
        {
            roundedWidth = width * roundedHeight / height;
        }

        return (roundedWidth, roundedHeight);
    }

    // [Spec] CSS Backgrounds 3 §3.5: space places whole tiles with the first
    // and last touching the area edges; with room for fewer than two it
    // places one tile at the position.
    private static BackgroundTileAxis Axis(BackgroundRepeatStyle style, double position, double size, double areaStart, double areaLength)
    {
        switch (style)
        {
            case BackgroundRepeatStyle.Repeat or BackgroundRepeatStyle.Round:
                return new BackgroundTileAxis(position, size, size, repeats: true);
            case BackgroundRepeatStyle.Space:
                var count = Math.Floor((areaLength / size) + 1e-9);
                if (count < 2)
                {
                    return BackgroundTileAxis.Single(position, size);
                }

                var gap = (areaLength - (count * size)) / (count - 1);
                return new BackgroundTileAxis(areaStart, size, size + gap, repeats: true);
            default:
                return BackgroundTileAxis.Single(position, size);
        }
    }
}
