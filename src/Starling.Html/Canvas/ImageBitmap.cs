// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Canvas;
using Starling.Common.Image;
using Starling.Dom;

namespace Starling.Html.Canvas;

/// <summary>HTML §8.10 <c>ImageOrientation</c>.</summary>
public enum ImageOrientation
{
    FromImage,
    FlipY,
}

/// <summary>HTML §8.10 <c>ResizeQuality</c>.</summary>
public enum ResizeQuality
{
    Pixelated,
    Low,
    Medium,
    High,
}

/// <summary>The <c>ImageBitmapOptions</c> members that change the pixels.</summary>
/// <param name="Orientation">Whether to flip the rows.</param>
/// <param name="Quality">How to resample a resized bitmap.</param>
public sealed record ImageBitmapOptions(ImageOrientation Orientation, ResizeQuality Quality)
{
    /// <summary>The output width, or null to follow the source rectangle. Positive.</summary>
    public int? ResizeWidth { get; init; }

    /// <summary>The output height, or null to follow the source rectangle. Positive.</summary>
    public int? ResizeHeight { get; init; }
}

/// <summary>HTML §8.10 <c>ImageBitmap</c>: pixels that draw without waiting.</summary>
public sealed class ImageBitmap
{
    private CanvasImage? _image;

    private ImageBitmap(CanvasImage image)
    {
        _image = image;
    }

    /// <summary>The width in pixels, 0 once closed.</summary>
    public int Width => _image?.Image.IntrinsicWidth ?? 0;

    /// <summary>The height in pixels, 0 once closed.</summary>
    public int Height => _image?.Image.IntrinsicHeight ?? 0;

    /// <summary>A bitmap that owns <paramref name="image"/> as it is.</summary>
    internal static ImageBitmap Wrap(CanvasImage image) => new(image);

    /// <summary>The pixels, or null once closed.</summary>
    internal CanvasImage? Image => _image;

    /// <summary>Releases the pixels. Drawing the bitmap then throws <c>InvalidStateError</c>.</summary>
    public void Close() => _image = null;

    /// <summary>
    /// HTML §8.10 <c>createImageBitmap</c> steps after the source is usable:
    /// crops <paramref name="source"/> to <paramref name="crop"/> (the whole
    /// image when null), resizes and flips it. Pixels of the crop outside the
    /// image are transparent black. Throws <c>InvalidStateError</c> when the
    /// output is too large to hold.
    /// </summary>
    public static ImageBitmap Create(CanvasImage source, CanvasRect? crop, ImageBitmapOptions options, ICanvasRasterizer rasterizer)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(rasterizer);
        var image = source.Image;
        var from = crop ?? new CanvasRect(0, 0, image.IntrinsicWidth, image.IntrinsicHeight);
        var fromWidth = Math.Abs(from.Width);
        var fromHeight = Math.Abs(from.Height);
        var width = options.ResizeWidth ?? (options.ResizeHeight is { } rh ? Math.Ceiling(fromWidth * rh / fromHeight) : fromWidth);
        var height = options.ResizeHeight ?? (options.ResizeWidth is { } rw ? Math.Ceiling(fromHeight * rw / fromWidth) : fromHeight);
        if (!CanvasSources.IsDrawableSize((long)width, (long)height))
        {
            throw DomException.Create("InvalidStateError", "The ImageBitmap is too large to allocate.");
        }

        if (crop is null && options.ResizeWidth is null && options.ResizeHeight is null && options.Orientation == ImageOrientation.FromImage)
        {
            return new ImageBitmap(source);
        }

        var (outputWidth, outputHeight) = ((int)width, (int)height);
        var surface = rasterizer.CreateSurface(outputWidth, outputHeight, opaque: false);
        if (CanvasSources.Clip(image, from, new CanvasRect(0, 0, outputWidth, outputHeight)) is var (clippedFrom, clippedTo))
        {
            var transform = options.Orientation == ImageOrientation.FlipY
                ? new CanvasMatrix(1, 0, 0, -1, 0, outputHeight)
                : CanvasMatrix.Identity;
            surface.DrawImage(image, clippedFrom, clippedTo, new CanvasDrawState(transform, 1, CanvasCompositeOperation.SourceOver)
            {
                ImageFilter = options.Quality == ResizeQuality.Pixelated ? CanvasImageFilter.Nearest : CanvasImageFilter.Smooth,
            });
        }

        return new ImageBitmap(new CanvasImage(surface.Snapshot(), source.OriginClean));
    }

    /// <summary>A bitmap of an <c>ImageData</c>'s pixels as they are now.
    /// Throws <c>InvalidStateError</c> when its buffer is detached.</summary>
    public static CanvasImage FromImageData(ImageData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var pixels = data.Pixels;
        if (pixels.IsEmpty)
        {
            throw DomException.Create("InvalidStateError", "The ImageData's buffer is detached.");
        }

        return new CanvasImage(DecodedImage.FromBuffer(data.Width, data.Height, pixels.ToArray()), OriginClean: true);
    }
}
