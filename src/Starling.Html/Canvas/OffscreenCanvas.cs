// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Image;
using Starling.Dom;

namespace Starling.Html.Canvas;

/// <summary>HTML §4.12.5.3 <c>OffscreenRenderingContextId</c>.</summary>
public enum OffscreenRenderingContextId
{
    TwoD,
    Bitmaprenderer,
    Webgl,
    Webgl2,
    Webgpu,
}

/// <summary>HTML §4.12.5.3 <c>OffscreenCanvas</c>: a canvas bitmap with no
/// element.</summary>
public sealed class OffscreenCanvas
{
    /// <summary>The largest width or height script can set: 2^53 - 1.</summary>
    public const long MaxDimension = (1L << 53) - 1;

    private readonly CanvasHost _host;
    private long _width;
    private long _height;

    /// <summary>A canvas of <paramref name="width"/> by <paramref name="height"/>.
    /// Throws <see cref="ArgumentOutOfRangeException"/> for a size outside 0
    /// to <see cref="MaxDimension"/>.</summary>
    public OffscreenCanvas(CanvasHost host, long width, long height)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _width = Check(width);
        _height = Check(height);
    }

    /// <summary>The 2D context, or null until <see cref="GetContext"/> makes one.</summary>
    public OffscreenCanvasRenderingContext2D? Context { get; private set; }

    /// <summary>HTML §4.12.5.3: setting the width replaces the bitmap and
    /// resets the context state.</summary>
    public long Width
    {
        get => _width;
        set
        {
            _width = Check(value);
            Context?.Resize(BitmapSize(_width), BitmapSize(_height));
        }
    }

    public long Height
    {
        get => _height;
        set
        {
            _height = Check(value);
            Context?.Resize(BitmapSize(_width), BitmapSize(_height));
        }
    }

    /// <summary>
    /// HTML §4.12.5.3 <c>getContext</c>: the 2D context for <c>"2d"</c>,
    /// made on the first call. Gives null for another kind of context, which
    /// this canvas does not support, and for any kind once a 2D context exists
    /// that is not that kind.
    /// </summary>
    public OffscreenCanvasRenderingContext2D? GetContext(OffscreenRenderingContextId contextId, CanvasContextSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (contextId != OffscreenRenderingContextId.TwoD)
        {
            return null;
        }

        return Context ??= new OffscreenCanvasRenderingContext2D(this, _host, settings, BitmapSize(_width), BitmapSize(_height));
    }

    /// <summary>
    /// HTML §4.12.5.3 <c>transferToImageBitmap</c>: the bitmap as an
    /// <c>ImageBitmap</c>, after which the canvas holds a new transparent
    /// bitmap. Throws <c>InvalidStateError</c> without a context or when the
    /// bitmap holds no pixels.
    /// </summary>
    public ImageBitmap TransferToImageBitmap()
    {
        if (Context is null)
        {
            throw DomException.Create("InvalidStateError", "The OffscreenCanvas has no rendering context.");
        }

        return Context.TransferBitmap() is { } image
            ? ImageBitmap.Wrap(image)
            : throw DomException.Create("InvalidStateError", "The OffscreenCanvas bitmap holds no pixels.");
    }

    /// <summary>
    /// HTML §4.12.5.3 <c>convertToBlob</c>: the bitmap encoded as PNG, or as
    /// JPEG or WebP when <paramref name="type"/> names one. Throws
    /// <c>SecurityError</c> once content from another origin was drawn and
    /// <c>IndexSizeError</c> for a bitmap with no pixels.
    /// </summary>
    public (byte[] Bytes, string MimeType) ConvertToBlob(string type, double? quality)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (Context is { OriginClean: false })
        {
            throw DomException.Create("SecurityError", "The OffscreenCanvas holds content from another origin.");
        }

        if (_width == 0 || _height == 0)
        {
            throw DomException.Create("IndexSizeError", "The OffscreenCanvas bitmap has no pixels.");
        }

        var (width, height) = (BitmapSize(_width), BitmapSize(_height));
        if (!CanvasSources.IsDrawableSize(width, height))
        {
            throw DomException.Create("EncodingError", "The OffscreenCanvas bitmap is too large to encode.");
        }

        var image = Context?.Snapshot() ?? DecodedImage.FromBuffer(width, height, new byte[width * height * 4]);
        return CanvasContext2D.EncodeImage(_host, image, type, quality);
    }

    /// <summary>The bitmap as a drawing source. Throws <c>InvalidStateError</c>
    /// for a bitmap with no pixels. Gives null when it is too large to draw.</summary>
    internal CanvasImage? AsSource()
    {
        if (_width == 0 || _height == 0)
        {
            throw DomException.Create("InvalidStateError", "The OffscreenCanvas bitmap has no pixels.");
        }

        var (width, height) = (BitmapSize(_width), BitmapSize(_height));
        if (!CanvasSources.IsDrawableSize(width, height))
        {
            return null;
        }

        return Context is { } context
            ? context.Snapshot() is { } snapshot ? new CanvasImage(snapshot, context.OriginClean) : null
            : new CanvasImage(DecodedImage.FromBuffer(width, height, new byte[width * height * 4]), OriginClean: true);
    }

    private static long Check(long value) =>
        value is >= 0 and <= MaxDimension ? value : throw new ArgumentOutOfRangeException(nameof(value), "The size is outside 0 to 2^53 - 1.");

    // A side too long for an int cannot hold pixels either way.
    private static int BitmapSize(long value) => (int)Math.Min(value, int.MaxValue);
}

/// <summary>HTML §4.12.5.3 <c>OffscreenCanvasRenderingContext2D</c>.</summary>
public sealed class OffscreenCanvasRenderingContext2D : CanvasContext2D
{
    internal OffscreenCanvasRenderingContext2D(OffscreenCanvas canvas, CanvasHost host, CanvasContextSettings settings, int width, int height)
        : base(host, settings, width, height)
    {
        Canvas = canvas;
    }

    /// <summary>The canvas this context draws on.</summary>
    public OffscreenCanvas Canvas { get; }

    internal void Resize(int width, int height) => ResizeBitmap(width, height);

    internal CanvasImage? TransferBitmap() => TakeBitmap();

    // Nothing paints an offscreen bitmap on its own, so no frame goes stale.
    private protected override void Changed()
    {
    }
}
