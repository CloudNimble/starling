// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Dom;

namespace Starling.Layout.Compositor;

/// <summary>
/// What a frame's transforms read beyond the box tree: the style each box
/// paints with, and the scroll offset of each scroll container. Paint and hit
/// testing build one from the same sources, so both see the same matrices.
/// </summary>
/// <param name="StyleOf">The style a box paints with in this frame.</param>
/// <param name="ScrollOffsets">The scroll offset of a scroll container, or
/// null when the host keeps no scroll state and every offset is zero.</param>
public sealed record TransformInputs(
    Func<Box.Box, ComputedStyle?> StyleOf,
    Func<Element, (double X, double Y)>? ScrollOffsets)
{
    /// <summary>The layout-time styles with no scroll offsets.</summary>
    public static TransformInputs LayoutStyles { get; } = new(static box => box.Style, null);
}
