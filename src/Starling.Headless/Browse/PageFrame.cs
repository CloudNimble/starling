// SPDX-License-Identifier: Apache-2.0
using Starling.Engine;
using Starling.Paint;

namespace Starling.Headless.Browse;

/// <summary>
/// The viewport the page lays out in, the device pixels per CSS pixel it is
/// painted at, and the exact size of its picture in device pixels. The picture
/// is the painted viewport with any rows and columns past the picture size cut
/// off, so it is never larger than the painted viewport.
/// </summary>
internal sealed record PageFrame
{
    private PageFrame(ViewportSize viewport, double scale, int pictureWidth, int pictureHeight)
    {
        Viewport = viewport;
        Scale = scale;
        PictureWidth = pictureWidth;
        PictureHeight = pictureHeight;
    }

    public ViewportSize Viewport { get; }

    public double Scale { get; }

    public int PictureWidth { get; }

    public int PictureHeight { get; }

    /// <summary>One device pixel per CSS pixel; the picture is the whole viewport.</summary>
    public static PageFrame Unscaled(ViewportSize viewport)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(viewport.Width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(viewport.Height, 1);
        return new PageFrame(viewport, 1, viewport.Width, viewport.Height);
    }

    /// <summary>
    /// Null when the scale is not finite and positive, the picture is empty or
    /// larger than the painted viewport, or the painted frame would not fit in
    /// one buffer.
    /// </summary>
    public static PageFrame? Scaled(ViewportSize viewport, double scale, int pictureWidth, int pictureHeight)
    {
        var deviceScale = (float)scale;
        if (viewport.Width < 1 || viewport.Height < 1 || !float.IsFinite(deviceScale) || deviceScale <= 0
            || pictureWidth < 1 || pictureHeight < 1)
        {
            return null;
        }

        var (paintedWidth, paintedHeight) = Painter.CpuViewportPixelSize(viewport.Width, viewport.Height, deviceScale);
        if (pictureWidth > paintedWidth || pictureHeight > paintedHeight
            || (long)paintedWidth * paintedHeight * 4 > Array.MaxLength)
        {
            return null;
        }

        return new PageFrame(viewport, deviceScale, pictureWidth, pictureHeight);
    }
}
