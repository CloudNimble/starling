// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Numerics;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Starling.Common.Canvas;
using Starling.Common.Image;
using Starling.Layout.Text;

namespace Starling.Paint.Canvas;

/// <summary>
/// The CPU canvas rasterizer. It shares the font lookup of page paint, so a
/// canvas finds the same bundled, system and <c>@font-face</c> fonts as text
/// in the page.
/// </summary>
public sealed class ImageSharpCanvasRasterizer : ICanvasRasterizer
{
    private readonly Lazy<FontCollection> _fonts;
    private readonly ConcurrentDictionary<(FontSpec Spec, float Size), Font> _fontCache = new();

    /// <summary>Creates a rasterizer that also finds the page's web fonts.</summary>
    /// <param name="webFonts">The page's <c>@font-face</c> fonts, or null for none.</param>
    public ImageSharpCanvasRasterizer(FontFaceRegistry? webFonts)
    {
        _fonts = new Lazy<FontCollection>(() => ImageSharpFontLookup.LoadCollection(webFonts));
    }

    public ICanvasSurface CreateSurface(int width, int height, bool opaque) => new ImageSharpCanvasSurface(this, width, height, opaque);

    public CanvasTextMeasure MeasureText(string text, CanvasFont font, CanvasTextOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(options);
        var resolved = ResolveFont(font);
        var textOptions = TextOptions(resolved, options);
        var advance = text.Length == 0 ? 0 : TextMeasurer.MeasureAdvance(text, textOptions).Width;
        var ink = text.Length == 0 ? FontRectangle.Empty : TextMeasurer.MeasureBounds(text, textOptions);
        var metrics = resolved.FontMetrics;
        var scale = resolved.Size / metrics.UnitsPerEm;
        var ascent = metrics.HorizontalMetrics.Ascender * scale;
        var descent = Math.Abs(metrics.HorizontalMetrics.Descender * scale);

        // The em box splits in the ratio of the font's ascent and descent;
        // the hanging baseline sits at 80% of the ascent, as in Chromium.
        var emAscent = ascent + descent > 0 ? font.SizePx * ascent / (ascent + descent) : font.SizePx;
        return new CanvasTextMeasure
        {
            Advance = advance,
            InkLeft = ink.IsEmpty ? 0 : -ink.Left,
            InkRight = ink.IsEmpty ? 0 : ink.Right,
            InkAscent = ink.IsEmpty ? 0 : -ink.Top,
            InkDescent = ink.IsEmpty ? 0 : ink.Bottom,
            FontAscent = ascent,
            FontDescent = descent,
            EmAscent = emAscent,
            EmDescent = font.SizePx - emAscent,
            HangingBaseline = ascent * 0.8,
            IdeographicBaseline = descent,
        };
    }

    public bool StrokeContains(CanvasPath path, CanvasStrokeStyle style, CanvasMatrix transform, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(style);
        return CanvasGeometry.StrokeOutline(path, style, transform) is { } outline
            && outline.Contains(new PointF((float)x, (float)y), IntersectionRule.NonZero, Vector2.One);
    }

    public byte[] Encode(DecodedImage image, CanvasImageFormat format, double? quality)
    {
        ArgumentNullException.ThrowIfNull(image);
        using var bitmap = SixLabors.ImageSharp.Image.LoadPixelData<Rgba32>(image.Pixels.Span, image.Width, image.Height);
        using var output = new MemoryStream();
        var level = quality is { } q && q >= 0 && q <= 1 ? (int?)Math.Round(q * 100) : null;
        switch (format)
        {
            case CanvasImageFormat.Jpeg:
                // JPEG has no alpha: canvas serialization composites onto opaque black.
                using (var opaque = bitmap.Clone(context => context.BackgroundColor(Color.Black)))
                {
                    opaque.SaveAsJpeg(output, new JpegEncoder { Quality = level ?? 92 });
                }

                break;
            case CanvasImageFormat.Webp:
                bitmap.SaveAsWebp(output, new WebpEncoder { FileFormat = WebpFileFormatType.Lossy, Quality = level ?? 80 });
                break;
            default:
                bitmap.SaveAsPng(output, new PngEncoder());
                break;
        }

        return output.ToArray();
    }

    /// <summary>Device-space bounds that hold every pixel the text can touch.</summary>
    internal RectangleF TextDeviceBounds(CanvasTextRun run, CanvasStrokeStyle? stroke, CanvasMatrix transform)
    {
        var font = ResolveFont(run.Font);
        var options = TextOptions(font, run.Options);
        var ink = TextMeasurer.MeasureBounds(run.Text, options);
        var pad = (stroke?.LineWidth ?? 0) * Math.Max(1, stroke?.MiterLimit ?? 1) + 1;
        double left = ink.Left - pad, top = ink.Top - pad, right = ink.Right + pad, bottom = ink.Bottom + pad;
        var local = RunTransform(run, transform);
        Span<(double X, double Y)> corners = [local.Apply(left, top), local.Apply(right, top), local.Apply(left, bottom), local.Apply(right, bottom)];
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (var (x, y) in corners)
        {
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }

        return RectangleF.FromLTRB((float)minX, (float)minY, (float)maxX, (float)maxY);
    }

    internal CanvasCoverage RasterizeText(Rectangle area, CanvasTextRun run, CanvasStrokeStyle? stroke, CanvasMatrix transform)
    {
        var font = ResolveFont(run.Font);
        var options = new RichTextOptions(font)
        {
            TextBaseline = TextBaseline.Alphabetic,
            FontFallbackResolver = ImageSharpFontLookup.SystemFallback,
            TextDirection = run.Options.RightToLeft ? TextDirection.RightToLeft : TextDirection.LeftToRight,
            KerningMode = run.Options.Kerning ? KerningMode.Standard : KerningMode.None,
            Tracking = (float)(run.Options.LetterSpacing / run.Font.SizePx),
        };
        var toDevice = CanvasGeometry.ToMatrix(RunTransform(run, transform));
        return CanvasCoverage.Rasterize(area, toDevice, IntersectionRule.NonZero, canvas =>
        {
            var white = Brushes.Solid(Color.White);
            if (stroke is null)
            {
                canvas.DrawText(options, run.Text, white, null);
                return;
            }

            var pen = new SolidPen(new PenOptions(Color.White, (float)stroke.LineWidth)
            {
                StrokeOptions = new StrokeOptions
                {
                    LineJoin = stroke.LineJoin switch
                    {
                        Common.Canvas.CanvasLineJoin.Round => LineJoin.Round,
                        Common.Canvas.CanvasLineJoin.Bevel => LineJoin.Bevel,
                        _ => LineJoin.MiterRevert,
                    },
                    LineCap = stroke.LineCap switch
                    {
                        Common.Canvas.CanvasLineCap.Round => LineCap.Round,
                        Common.Canvas.CanvasLineCap.Square => LineCap.Square,
                        _ => LineCap.Butt,
                    },
                    MiterLimit = stroke.MiterLimit,
                },
            });
            canvas.DrawText(options, run.Text, null, pen);
        });
    }

    private static CanvasMatrix RunTransform(CanvasTextRun run, CanvasMatrix transform) =>
        transform.Multiply(new CanvasMatrix(run.ScaleX, 0, 0, 1, run.X, run.Y));

    private static TextOptions TextOptions(Font font, CanvasTextOptions options) => new(font)
    {
        TextBaseline = TextBaseline.Alphabetic,
        FontFallbackResolver = ImageSharpFontLookup.SystemFallback,
        TextDirection = options.RightToLeft ? TextDirection.RightToLeft : TextDirection.LeftToRight,
        KerningMode = options.Kerning ? KerningMode.Standard : KerningMode.None,
        Tracking = (float)(options.LetterSpacing / font.Size),
    };

    private Font ResolveFont(CanvasFont font)
    {
        var spec = new FontSpec(font.Families, font.Weight >= 600, font.Italic,
            [new Layout.Text.FontVariation("wght", font.Weight)]);
        var size = (float)font.SizePx;
        return _fontCache.GetOrAdd((spec, size), static (key, fonts) => ImageSharpFontLookup.CreateFont(fonts.Value, key.Spec, key.Size), _fonts);
    }
}
