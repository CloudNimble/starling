// SPDX-License-Identifier: Apache-2.0
using System.Buffers;
using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Starling.Paint.DisplayList;

namespace Starling.Paint.Compositing;

/// <summary>
/// Composites straight-alpha layers through <see cref="BlendMath"/>, so CSS
/// groups, SVG <c>mix-blend-mode</c> and <c>feBlend</c> share one blend.
/// </summary>
internal static class LayerComposite
{
    /// <summary>Blends <paramref name="source"/> pixels over the premultiplied
    /// <paramref name="backdrop"/> run at the same index, in place.</summary>
    public static void CompositeRow(BlendMode mode, ReadOnlySpan<Rgba32> source, Span<Vector4> backdrop)
    {
        var count = Math.Min(source.Length, backdrop.Length);
        if (count <= 0)
        {
            return;
        }

        var rented = ArrayPool<Vector4>.Shared.Rent(count);
        try
        {
            var row = rented.AsSpan(0, count);
            PixelOperations<Rgba32>.Instance.ToVector4(Configuration.Default, source[..count], row, PixelConversionModifiers.Premultiply);
            BlendMath.CompositeRow(mode, row, backdrop[..count]);
        }
        finally
        {
            ArrayPool<Vector4>.Shared.Return(rented);
        }
    }

    /// <summary>Blends <paramref name="source"/> over <paramref name="target"/>
    /// in place. The images have the same size.</summary>
    public static void CompositeOnto(Image<Rgba32> target, Image<Rgba32> source, BlendMode mode)
    {
        var width = target.Width;
        target.ProcessPixelRows(source, (targetRows, sourceRows) =>
        {
            var rented = ArrayPool<Vector4>.Shared.Rent(width);
            try
            {
                var backdrop = rented.AsSpan(0, width);
                for (var y = 0; y < targetRows.Height; y++)
                {
                    var targetRow = targetRows.GetRowSpan(y);
                    PixelOperations<Rgba32>.Instance.ToVector4(Configuration.Default, targetRow, backdrop, PixelConversionModifiers.Premultiply);
                    CompositeRow(mode, sourceRows.GetRowSpan(y), backdrop);
                    PixelOperations<Rgba32>.Instance.FromVector4Destructive(Configuration.Default, backdrop, targetRow, PixelConversionModifiers.Premultiply);
                }
            }
            finally
            {
                ArrayPool<Vector4>.Shared.Return(rented);
            }
        });
    }
}
