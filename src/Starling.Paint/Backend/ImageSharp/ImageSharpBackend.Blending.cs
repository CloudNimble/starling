// SPDX-License-Identifier: Apache-2.0
using System.Buffers;
using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Starling.Css.Values;
using Starling.Paint.Compositing;
using Starling.Paint.DisplayList;
using LayoutRect = Starling.Layout.Rect;

namespace Starling.Paint.Backend;

/// <summary>
/// Isolated groups and blend modes (Compositing and Blending 1). A group
/// renders into a device-space surface over its visible bounds. An apply
/// barrier on the enclosing canvas then reads the backdrop painted so far and
/// writes back the blended result, so the enclosing clip still crops it.
/// </summary>
internal sealed partial class ImageSharpBackend
{
    private void ApplyBlendGroup(DrawingCanvas canvas, IReadOnlyList<DisplayItem> items, int start, int end,
        PushBlendGroup group, float scale, DisposableBag pendingImageSources, Stack<Matrix2D> transforms, LayoutRect target)
    {
        var current = transforms.Peek();
        var aabb = TransformedAabb(UnionGroupBounds(items, start, end, group.Bounds), current);
        var window = Rectangle.Intersect(
            Rectangle.FromLTRB(
                (int)Math.Floor(aabb.X * scale), (int)Math.Floor(aabb.Y * scale),
                (int)Math.Ceiling(aabb.Right * scale), (int)Math.Ceiling(aabb.Bottom * scale)),
            ToDeviceTarget(target, scale));
        if (window.Width <= 0 || window.Height <= 0)
        {
            return;
        }

        if (IsOversizedLayer(window))
        {
            var j = start;
            while (j < end)
            {
                j = ApplyAt(canvas, items, j, scale, pendingImageSources, transforms, target);
            }

            return;
        }

        var layer = new PooledLayer(window.Width, window.Height);
        pendingImageSources.Add(layer);

        // The layer is in device pixels, offset to the window, so it lines up
        // with the backdrop pixel for pixel under any transform.
        var layerTransform = Matrix2D.Translate(-window.X / (double)scale, -window.Y / (double)scale).Multiply(current);
        var layerTarget = new LayoutRect(0, 0, window.Width / (double)scale, window.Height / (double)scale);
        layer.Image.Mutate(ctx => ctx.Paint(c =>
        {
            var layerTransforms = new Stack<Matrix2D>();
            layerTransforms.Push(layerTransform);
            c.Save(new DrawingOptions { Transform = ToCanvasMatrix(layerTransform, scale) });
            var i = start;
            while (i < end)
            {
                i = ApplyAt(c, items, i, scale, pendingImageSources, layerTransforms, layerTarget);
            }

            c.Restore();
        }));

        var mode = group.Mode;
        canvas.Save(new DrawingOptions { Transform = Matrix4x4.Identity });
        canvas.Apply(window, ctx => ctx.ProcessPixelRowsAsVector4(
            (backdrop, offset) => layer.CompositeRowOnto(mode, offset, backdrop),
            PixelConversionModifiers.Premultiply));
        canvas.Restore();
    }

    /// <summary>A transparent group surface over a pooled pixel buffer.</summary>
    private sealed class PooledLayer : IDisposable
    {
        private readonly Rgba32[] _pixels;

        public PooledLayer(int width, int height)
        {
            Width = width;
            var length = width * height;
            _pixels = ArrayPool<Rgba32>.Shared.Rent(length);
            Array.Clear(_pixels, 0, length);
            Image = SixLabors.ImageSharp.Image.WrapMemory<Rgba32>(_pixels.AsMemory(0, length), width, height);
        }

        public int Width { get; }

        public Image<Rgba32> Image { get; }

        /// <summary>Composites the layer pixels starting at
        /// <paramref name="offset"/> onto a premultiplied backdrop run.</summary>
        public void CompositeRowOnto(BlendMode mode, Point offset, Span<Vector4> backdrop)
        {
            var count = Math.Min(backdrop.Length, Width - offset.X);
            if (count <= 0)
            {
                return;
            }

            var source = ArrayPool<Vector4>.Shared.Rent(count);
            try
            {
                var row = source.AsSpan(0, count);
                PixelOperations<Rgba32>.Instance.ToVector4(
                    Configuration.Default, _pixels.AsSpan(offset.Y * Width + offset.X, count), row, PixelConversionModifiers.Premultiply);
                BlendMath.CompositeRow(mode, row, backdrop);
            }
            finally
            {
                ArrayPool<Vector4>.Shared.Return(source);
            }
        }

        public void Dispose()
        {
            Image.Dispose();
            ArrayPool<Rgba32>.Shared.Return(_pixels);
        }
    }
}
