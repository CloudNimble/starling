// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using System.Runtime.InteropServices;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Processing.Processors.Transforms;
using Starling.Paint.DisplayList;
using Starling.Paint.Gradients;

namespace Starling.Paint.Backend;

/// <summary>
/// Fills a shape with a tiled background layer. Each device pixel maps back
/// to page CSS px and then into the tile grid, so one fill covers every tile.
/// The tile is a raster at about device resolution, built once per
/// image and size, or for a large gradient tile the gradient itself.
/// </summary>
internal sealed class BackgroundLayerBrush : Brush
{
    // Above this many device pixels a gradient tile is evaluated per pixel
    // instead of rasterized, so a page-sized gradient allocates nothing.
    private const long MaxGradientTilePixels = 1L << 20;

    // A raster tile larger than this many device pixels samples the decoded
    // image at its own resolution.
    private const long MaxRasterTilePixels = 1L << 24;

    private readonly BackgroundTileImage _image;
    private readonly BackgroundTiling _tiling;
    private readonly BackgroundTileCache _cache;
    private readonly IResampler _resampler;
    private readonly Matrix4x4 _toDevice;

    public BackgroundLayerBrush(BackgroundTileImage image, BackgroundTiling tiling, BackgroundTileCache cache, IResampler resampler)
        : this(image, tiling, cache, resampler, Matrix4x4.Identity)
    {
    }

    private BackgroundLayerBrush(BackgroundTileImage image, BackgroundTiling tiling, BackgroundTileCache cache, IResampler resampler, Matrix4x4 toDevice)
    {
        _image = image;
        _tiling = tiling;
        _cache = cache;
        _resampler = resampler;
        _toDevice = toDevice;
    }

    public override Brush Transform(Matrix4x4 matrix, Rectangle sourceInterest, Rectangle preparedInterest)
        => new BackgroundLayerBrush(_image, _tiling, _cache, _resampler, _toDevice * matrix);

    public override BrushRenderer<TPixel> CreateRenderer<TPixel>(Configuration configuration, GraphicsOptions options, int canvasWidth, RectangleF region)
    {
        var m = _toDevice;
        var scaleX = Math.Sqrt((m.M11 * (double)m.M11) + (m.M12 * (double)m.M12));
        var scaleY = Math.Sqrt((m.M21 * (double)m.M21) + (m.M22 * (double)m.M22));
        var deviceWidth = Math.Max(1, (int)Math.Round(_tiling.X.Size * scaleX));
        var deviceHeight = Math.Max(1, (int)Math.Round(_tiling.Y.Size * scaleY));

        TileSource source;
        if (_image is BackgroundTileImage.Raster raster)
        {
            source = (long)deviceWidth * deviceHeight <= MaxRasterTilePixels
                ? _cache.GetRaster(raster.Source, deviceWidth, deviceHeight, _resampler)
                : _cache.GetRaster(raster.Source, raster.Source.Width, raster.Source.Height, _resampler);
        }
        else
        {
            var gradient = ((BackgroundTileImage.Gradient)_image).Value;
            var repeats = _tiling.X.Repeats || _tiling.Y.Repeats;
            source = repeats && (long)deviceWidth * deviceHeight <= MaxGradientTilePixels
                ? _cache.GetGradient(gradient, _tiling.X.Size, _tiling.Y.Size, deviceWidth, deviceHeight)
                : TileSource.FromShader(GradientShader.Create(gradient, _tiling.X.Size, _tiling.Y.Size, Math.Max(scaleX, scaleY)));
        }

        return new Renderer<TPixel>(configuration, options, canvasWidth, _tiling, source, m);
    }

    public override bool Equals(Brush? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    private sealed class Renderer<TPixel> : BrushRenderer<TPixel>
        where TPixel : unmanaged, IPixel<TPixel>
    {
        private readonly PixelBlender<TPixel> _blender;
        private readonly BackgroundTiling _tiling;
        private readonly TileSource _source;

        // Device pixel to page CSS px, in double so that tiles deep in a long
        // page keep sub-pixel positions.
        private readonly double _a;
        private readonly double _b;
        private readonly double _c;
        private readonly double _d;
        private readonly double _e;
        private readonly double _f;
        private readonly bool _invertible;

        public Renderer(Configuration configuration, GraphicsOptions options, int canvasWidth, BackgroundTiling tiling, TileSource source, Matrix4x4 toDevice)
            : base(configuration, options, canvasWidth)
        {
            _blender = PixelOperations<TPixel>.Instance.GetPixelBlender(options);
            _tiling = tiling;
            _source = source;

            double m11 = toDevice.M11, m12 = toDevice.M12, m21 = toDevice.M21, m22 = toDevice.M22;
            var det = (m11 * m22) - (m12 * m21);
            _invertible = Math.Abs(det) > 1e-12;
            if (_invertible)
            {
                _a = m22 / det;
                _b = -m12 / det;
                _c = -m21 / det;
                _d = m11 / det;
                _e = -((toDevice.M41 * _a) + (toDevice.M42 * _c));
                _f = -((toDevice.M41 * _b) + (toDevice.M42 * _d));
            }
        }

        public override void Apply(Span<TPixel> destinationRow, ReadOnlySpan<float> scanline, int x, int y, BrushWorkspace<TPixel> workspace)
        {
            if (!_invertible)
            {
                return;
            }

            var count = scanline.Length;
            var overlays = workspace.GetOverlays(count);
            var amounts = workspace.GetAmounts(count);
            var px = x + 0.5;
            var py = y + 0.5;
            var u = (px * _a) + (py * _c) + _e;
            var v = (px * _b) + (py * _d) + _f;
            var tileX = _tiling.X;
            var tileY = _tiling.Y;
            for (var i = 0; i < count; i++, u += _a, v += _b)
            {
                var coverage = scanline[i];
                if (coverage <= 0 || !TryLocal(u, tileX, out var lx) || !TryLocal(v, tileY, out var ly))
                {
                    amounts[i] = 0;
                    overlays[i] = default;
                    continue;
                }

                var color = _source.Sample(lx / tileX.Size, ly / tileY.Size);
                overlays[i] = TPixel.FromRgba32(color);
                amounts[i] = color.A == 0 ? 0 : coverage;
            }

            _blender.Blend(Configuration, destinationRow, destinationRow, overlays, amounts);
        }

        private static bool TryLocal(double coordinate, BackgroundTileAxis axis, out double local)
        {
            local = coordinate - axis.Origin;
            if (axis.Repeats)
            {
                local -= Math.Floor(local / axis.Step) * axis.Step;
            }

            return local >= 0 && local < axis.Size;
        }
    }
}

/// <summary>The pixels of one tile, sampled by fraction of the tile box.</summary>
internal sealed class TileSource
{
    private readonly Rgba32[]? _pixels;
    private readonly int _width;
    private readonly int _height;
    private readonly GradientShader? _shader;

    private TileSource(Rgba32[]? pixels, int width, int height, GradientShader? shader)
    {
        _pixels = pixels;
        _width = width;
        _height = height;
        _shader = shader;
    }

    public static TileSource Empty { get; } = new(null, 0, 0, null);

    public long Bytes => _pixels is null ? 0 : _pixels.LongLength * 4;

    /// <summary>A straight-alpha raster of <paramref name="width"/> by <paramref name="height"/> pixels.</summary>
    public static TileSource FromPixels(Rgba32[] pixels, int width, int height) => new(pixels, width, height, null);

    /// <summary>The gradient evaluated per sample; empty when <paramref name="shader"/> is null.</summary>
    public static TileSource FromShader(GradientShader? shader) => shader is null ? Empty : new(null, 0, 0, shader);

    /// <summary>The straight-alpha color at fractions <paramref name="fx"/>, <paramref name="fy"/> (0..1) of the tile.</summary>
    public Rgba32 Sample(double fx, double fy)
    {
        if (_pixels is not null)
        {
            var ix = Math.Min((int)(fx * _width), _width - 1);
            var iy = Math.Min((int)(fy * _height), _height - 1);
            return _pixels[(iy * _width) + ix];
        }

        if (_shader is not null)
        {
            return ToStraight(_shader.Sample(fx * _shader.Width, fy * _shader.Height));
        }

        return default;
    }

    public static Rgba32 ToStraight(PremultipliedColor c)
    {
        if (c.A <= 0)
        {
            return default;
        }

        var inverse = 255f / c.A;
        return new Rgba32(
            (byte)Math.Clamp((c.R * inverse) + 0.5f, 0, 255),
            (byte)Math.Clamp((c.G * inverse) + 0.5f, 0, 255),
            (byte)Math.Clamp((c.B * inverse) + 0.5f, 0, 255),
            (byte)Math.Clamp((c.A * 255f) + 0.5f, 0, 255));
    }
}

/// <summary>
/// Tile rasters for one backend, keyed by image and device size. A page that
/// repeats the same image or gradient in many boxes rasterizes it once.
/// </summary>
internal sealed class BackgroundTileCache
{
    private const long BudgetBytes = 64L * 1024 * 1024;

    private readonly object _gate = new();
    private readonly Dictionary<RasterKey, TileSource> _rasters = [];
    private readonly Dictionary<GradientKey, TileSource> _gradients = [];
    private long _bytes;

    public TileSource GetRaster(Common.Image.DecodedImage image, int width, int height, IResampler resampler)
    {
        var key = new RasterKey(image, width, height);
        lock (_gate)
        {
            if (_rasters.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        // A vector image draws afresh at the tile's device size.
        if (image.Vector is { } vector && (width != image.Width || height != image.Height))
        {
            using var drawn = vector.Rasterize(width, height);
            return Remember(_rasters, key, Resample(drawn, width, height, resampler));
        }

        return Remember(_rasters, key, Resample(image, width, height, resampler));
    }

    private static TileSource Resample(Common.Image.DecodedImage image, int width, int height, IResampler resampler)
    {
        var pixels = new Rgba32[width * height];
        var source = MemoryMarshal.Cast<byte, Rgba32>(image.Pixels.Span);
        if (width == image.Width && height == image.Height)
        {
            source[..pixels.Length].CopyTo(pixels);
        }
        else
        {
            using var decoded = Image.LoadPixelData<Rgba32>(source[..(image.Width * image.Height)], image.Width, image.Height);
            decoded.Mutate(ctx => ctx.Resize(new ResizeOptions
            {
                Size = new Size(width, height),
                Mode = ResizeMode.Stretch,
                Sampler = resampler,
                PremultiplyAlpha = true,
            }));
            decoded.CopyPixelDataTo(pixels);
        }

        return TileSource.FromPixels(pixels, width, height);
    }

    public TileSource GetGradient(Css.Values.CssGradient gradient, double width, double height, int deviceWidth, int deviceHeight)
    {
        var key = new GradientKey(gradient, width, height, deviceWidth, deviceHeight);
        lock (_gate)
        {
            if (_gradients.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        var shader = GradientShader.Create(gradient, width, height, Math.Max(deviceWidth / width, deviceHeight / height));
        if (shader is null)
        {
            return TileSource.Empty;
        }

        var pixels = new Rgba32[deviceWidth * deviceHeight];
        var stepX = width / deviceWidth;
        var stepY = height / deviceHeight;
        for (var row = 0; row < deviceHeight; row++)
        {
            var cy = (row + 0.5) * stepY;
            for (var col = 0; col < deviceWidth; col++)
            {
                pixels[(row * deviceWidth) + col] = TileSource.ToStraight(shader.Sample((col + 0.5) * stepX, cy));
            }
        }

        return Remember(_gradients, key, TileSource.FromPixels(pixels, deviceWidth, deviceHeight));
    }

    private TileSource Remember<TKey>(Dictionary<TKey, TileSource> map, TKey key, TileSource tile)
        where TKey : notnull
    {
        lock (_gate)
        {
            if (_bytes + tile.Bytes <= BudgetBytes)
            {
                map[key] = tile;
                _bytes += tile.Bytes;
            }
        }

        return tile;
    }

    private readonly record struct RasterKey(Common.Image.DecodedImage Image, int Width, int Height);

    private readonly record struct GradientKey(Css.Values.CssGradient Gradient, double Width, double Height, int DeviceWidth, int DeviceHeight);
}
