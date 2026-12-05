// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Html.Canvas;

/// <summary>The color spaces of HTML §4.12.5.1.2.</summary>
public enum PredefinedColorSpace
{
    Srgb,
    SrgbLinear,
    DisplayP3,
    DisplayP3Linear,
}

/// <summary>HTML §4.12.5.1.17: the pixel formats of <see cref="ImageData"/>.</summary>
public enum ImageDataPixelFormat
{
    RgbaUnorm8,
    RgbaFloat16,
}

/// <summary>The memory behind an <see cref="ImageData"/>. A script array
/// can lose its memory when script detaches its buffer, so the span can
/// shrink to empty.</summary>
public abstract class ImageDataPixels
{
    public abstract Span<byte> Span { get; }
}

/// <summary>
/// HTML §4.12.5.1.17: straight-alpha RGBA pixels with a size. The pixel
/// memory is the script's <c>Uint8ClampedArray</c>, so writes from either
/// side are seen by the other.
/// </summary>
public sealed class ImageData
{
    /// <summary>The most pixels one image data or canvas bitmap holds: 4096 by
    /// 4096, or 64 MiB of RGBA.</summary>
    public const int MaxPixels = 1 << 24;

    private readonly ImageDataPixels _data;

    private ImageData(int width, int height, ImageDataPixels data, PredefinedColorSpace colorSpace)
    {
        Width = width;
        Height = height;
        _data = data;
        ColorSpace = colorSpace;
    }

    public int Width { get; }

    public int Height { get; }

    public PredefinedColorSpace ColorSpace { get; }

    public ImageDataPixelFormat PixelFormat => ImageDataPixelFormat.RgbaUnorm8;

    /// <summary>The pixels, row by row. Empty once script detaches the
    /// array's buffer.</summary>
    public Span<byte> Pixels => _data.Span;

    /// <summary>New transparent black pixels. Throws <c>IndexSizeError</c>
    /// when a side is zero and <see cref="ArgumentOutOfRangeException"/>,
    /// which script sees as a <c>RangeError</c>, past <see cref="MaxPixels"/>.</summary>
    public static ImageData Create(long width, long height, PredefinedColorSpace colorSpace)
    {
        CheckSize(width, height);
        return new ImageData((int)width, (int)height, new ArrayPixels(new byte[width * height * 4]), colorSpace);
    }

    /// <summary>
    /// HTML §4.12.5.1.17 "initialize an ImageData" over script pixels. A null
    /// <paramref name="height"/> takes the rows the data holds. Throws
    /// <c>InvalidStateError</c> for empty data, and <c>IndexSizeError</c> when
    /// the data is not whole rows of <paramref name="width"/> pixels or
    /// <paramref name="height"/> disagrees with it.
    /// </summary>
    public static ImageData Wrap(ImageDataPixels data, long width, long? height, PredefinedColorSpace colorSpace)
    {
        ArgumentNullException.ThrowIfNull(data);
        var length = data.Span.Length;
        if (length == 0 || length % 4 != 0)
        {
            throw length == 0
                ? DomException.Create("InvalidStateError", "The data is empty.")
                : DomException.Create("InvalidStateError", "The data length is not a multiple of 4.");
        }

        var pixels = length / 4;
        if (width == 0 || pixels % width != 0)
        {
            throw DomException.Create("IndexSizeError", "The data is not whole rows of the width.");
        }

        var rows = pixels / width;
        if (height is { } h && h != rows)
        {
            throw DomException.Create("IndexSizeError", "The height does not match the data.");
        }

        CheckSize(width, rows);
        return new ImageData((int)width, (int)rows, data, colorSpace);
    }

    private sealed class ArrayPixels(byte[] bytes) : ImageDataPixels
    {
        public override Span<byte> Span => bytes;
    }

    private static void CheckSize(long width, long height)
    {
        if (width == 0 || height == 0)
        {
            throw DomException.Create("IndexSizeError", "The width and height must not be zero.");
        }

        if (width * height > MaxPixels)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The image data is larger than this engine allows.");
        }
    }
}
