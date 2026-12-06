// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;

namespace Starling.Paint.Backend;

/// <summary>A glyph mask placed with its top-left at a device pixel.</summary>
internal readonly record struct PlacedGlyph(int X, int Y, GlyphMask Mask);

/// <summary>
/// Paints the glyph masks of one text run in a solid color. Fill a whole-pixel rectangle that holds every
/// glyph with it: each pixel then blends each glyph's coverage in turn, as one fill per glyph would.
/// </summary>
internal sealed class GlyphRunBrush(Color color, PlacedGlyph[] glyphs, GlyphMaskBatch batch) : Brush
{
    public override BrushRenderer<TPixel> CreateRenderer<TPixel>(Configuration configuration, GraphicsOptions options,
        int canvasWidth, RectangleF region)
    {
        batch.Rasterize();
        return new Renderer<TPixel>(configuration, options, canvasWidth, color.ToPixel<TPixel>(), glyphs);
    }

    public override bool Equals(Brush? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);

    private sealed class Renderer<TPixel>(Configuration configuration, GraphicsOptions options, int canvasWidth,
        TPixel color, PlacedGlyph[] glyphs)
        : BrushRenderer<TPixel>(configuration, options, canvasWidth)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        private readonly PixelBlender<TPixel> _blender = PixelOperations<TPixel>.Instance.GetPixelBlender(options);

        public override void Apply(Span<TPixel> destinationRow, ReadOnlySpan<float> scanline, int x, int y,
            BrushWorkspace<TPixel> workspace)
        {
            var length = Math.Min(destinationRow.Length, scanline.Length);
            var end = x + length;
            foreach (var glyph in glyphs)
            {
                var mask = glyph.Mask;
                var row = y - glyph.Y;
                if ((uint)row >= (uint)mask.Height || glyph.X >= end || glyph.X + mask.Width <= x)
                {
                    continue;
                }

                var coverage = mask.Coverage.AsSpan(row * mask.Width, mask.Width);
                for (var s = mask.RowSpans[row]; s < mask.RowSpans[row + 1]; s++)
                {
                    var from = Math.Max(glyph.X + mask.Spans[2 * s], x);
                    var to = Math.Min(glyph.X + mask.Spans[2 * s] + mask.Spans[(2 * s) + 1], end);
                    if (to <= from)
                    {
                        continue;
                    }

                    var count = to - from;
                    var amounts = workspace.GetAmounts(count);
                    var source = coverage.Slice(from - glyph.X, count);
                    var cover = scanline.Slice(from - x, count);
                    for (var i = 0; i < count; i++)
                    {
                        amounts[i] = cover[i] * source[i];
                    }

                    var target = destinationRow.Slice(from - x, count);
                    _blender.BlendWithCoverage(Configuration, target, target, color, Options.BlendPercentage, amounts,
                        workspace.GetBlendScratch(count, 2));
                }
            }
        }
    }
}
