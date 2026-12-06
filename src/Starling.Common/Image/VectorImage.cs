// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Image;

/// <summary>
/// A resolution-independent image, such as an SVG document. It keeps its
/// source, not pixels, and rasterizes at the device size it is drawn at.
/// </summary>
/// <remarks>
/// Each image keeps its few most recently used rasters, so a repeated frame
/// or a scroll reuses them, and a new size or device scale draws a new one.
/// The rasters are not pooled: a display list that still holds an evicted
/// raster keeps it alive until the collector frees it.
/// </remarks>
public abstract class VectorImage : ImageSource
{
    private readonly PixelBudget? _budget;

    /// <summary>An image whose cached rasters <paramref name="budget"/>
    /// charges, each until it leaves the cache; null for an image no page owns.</summary>
    protected VectorImage(PixelBudget? budget)
    {
        _budget = budget;
    }

    /// <summary>The largest raster, in pixels. A larger request draws at a
    /// reduced size with the same aspect, which the caller scales up.</summary>
    public const long MaxRasterPixels = 16L * 1024 * 1024;

    private const int MaxRasterAxis = 16384;
    private const int CachedRasters = 4;

    private readonly Lock _gate = new();
    private readonly LinkedList<CachedRaster> _rasters = new();

    // The raster at the concrete size outlives the recent ones, so every
    // holder of it, such as a pixel budget charge, sees the same pixels.
    private (RasterKey Key, DecodedImage Raster)? _concrete;

    /// <inheritdoc/>
    public override DecodedImage PixelsAtConcreteSize(double defaultWidth, double defaultHeight)
    {
        var (width, height) = ConcreteSize(defaultWidth, defaultHeight);
        var raster = Rasterize(Math.Max(1, (int)Math.Ceiling(width)), Math.Max(1, (int)Math.Ceiling(height)), 1f);
        lock (_gate)
        {
            _concrete = (new RasterKey(raster.Width, raster.Height, 1f), raster);
        }

        return raster;
    }

    /// <summary>
    /// The image drawn at <paramref name="width"/> x <paramref name="height"/>
    /// device pixels, its viewport spanning the whole raster.
    /// <paramref name="scale"/> is the device pixels per CSS pixel, which maps
    /// user units when the image has no coordinate system of its own. The
    /// caller must not dispose the result.
    /// </summary>
    public DecodedImage Rasterize(int width, int height, float scale)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (!(scale > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(scale));
        }

        var reduce = Math.Min(1d, Math.Min(Math.Sqrt(MaxRasterPixels / ((double)width * height)), MaxRasterAxis / (double)Math.Max(width, height)));
        if (reduce < 1)
        {
            width = Math.Max(1, (int)(width * reduce));
            height = Math.Max(1, (int)(height * reduce));
            scale = (float)(scale * reduce);
        }

        var key = new RasterKey(width, height, scale);
        lock (_gate)
        {
            if (_concrete is { } concrete && concrete.Key == key)
            {
                return concrete.Raster;
            }

            for (var node = _rasters.First; node is not null; node = node.Next)
            {
                if (node.Value.Key == key)
                {
                    _rasters.Remove(node);
                    _rasters.AddFirst(node);
                    return node.Value.Raster;
                }
            }
        }

        var pixels = new byte[checked(width * height * 4)];
        Render(pixels, width, height, scale);
        var raster = DecodedImage.FromBuffer(width, height, pixels);
        var lease = Charge(raster);
        if (_budget is not null && lease is null)
        {
            // The budget has no room even without this image's other rasters:
            // the raster serves this draw only and is not kept.
            return raster;
        }

        lock (_gate)
        {
            _rasters.AddFirst(new CachedRaster(key, raster, lease));
            while (_rasters.Count > CachedRasters)
            {
                _rasters.Last!.Value.Lease?.Release();
                _rasters.RemoveLast();
            }
        }

        return raster;
    }

    /// <summary>Drops every cached raster and its budget charge, for an
    /// image whose content changed.</summary>
    protected void DropRasters()
    {
        lock (_gate)
        {
            foreach (var cached in _rasters)
            {
                cached.Lease?.Release();
            }

            _rasters.Clear();
            _concrete = null;
        }
    }

    /// <summary>
    /// Replaces each cached raster with a new one drawn from a copy of its
    /// pixels by <see cref="RenderChange"/>, for an image whose content
    /// changed in part. A raster that cannot be redrawn in part is dropped.
    /// </summary>
    protected void RepaintRasters()
    {
        List<CachedRaster> cached;
        (RasterKey Key, DecodedImage Raster)? concrete;
        lock (_gate)
        {
            cached = [.. _rasters];
            concrete = _concrete;
            _rasters.Clear();
            _concrete = null;
        }

        // Each display list that holds an old raster keeps its pixels.
        foreach (var entry in cached)
        {
            entry.Lease?.Release();
            if (Repaint(entry.Key, entry.Raster) is not { } raster)
            {
                continue;
            }

            var lease = Charge(raster);
            if (_budget is not null && lease is null)
            {
                continue;
            }

            lock (_gate)
            {
                _rasters.AddLast(new CachedRaster(entry.Key, raster, lease));
            }
        }

        if (concrete is { } c && Repaint(c.Key, c.Raster) is { } repainted)
        {
            lock (_gate)
            {
                _concrete = (c.Key, repainted);
            }
        }
    }

    private DecodedImage? Repaint(RasterKey key, DecodedImage old)
    {
        var pixels = old.Pixels.ToArray();
        return RenderChange(pixels, key.Width, key.Height, key.Scale) ? DecodedImage.FromBuffer(key.Width, key.Height, pixels) : null;
    }

    /// <summary>
    /// Draws the changed part of the image into <paramref name="rgba"/>, which
    /// holds the image as it was drawn before the change, in the format of
    /// <see cref="Render"/>. False when the change cannot be drawn in part;
    /// <paramref name="rgba"/> is then unspecified. Default: false.
    /// </summary>
    protected virtual bool RenderChange(Span<byte> rgba, int width, int height, float scale) => false;

    // Charges a new raster, dropping this image's cached rasters to make room.
    private PixelLease<DecodedImage>? Charge(DecodedImage raster)
    {
        if (_budget is null)
        {
            return null;
        }

        var bytes = (long)raster.Width * raster.Height * 4;
        while (true)
        {
            if (_budget.TryLease(raster, bytes) is { } lease)
            {
                return lease;
            }

            lock (_gate)
            {
                if (_rasters.Last is not { } oldest)
                {
                    return null;
                }

                oldest.Value.Lease?.Release();
                _rasters.RemoveLast();
            }
        }
    }

    /// <summary>
    /// Draws the image into <paramref name="rgba"/>: straight-alpha RGBA8888,
    /// top-down, <paramref name="width"/> x <paramref name="height"/>,
    /// initially transparent.
    /// </summary>
    protected abstract void Render(Span<byte> rgba, int width, int height, float scale);

    private readonly record struct RasterKey(int Width, int Height, float Scale);

    private readonly record struct CachedRaster(RasterKey Key, DecodedImage Raster, PixelLease<DecodedImage>? Lease);
}
