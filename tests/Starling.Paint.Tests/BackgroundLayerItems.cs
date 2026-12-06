// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Values;
using Starling.Paint.DisplayList;
using LayoutRect = Starling.Layout.Rect;

namespace Starling.Paint.Tests;

internal static class BackgroundLayerItems
{
    /// <summary>One untiled gradient stretched over <paramref name="area"/>.</summary>
    public static DrawBackgroundLayer Gradient(LayoutRect area, CssGradient gradient, CornerRadii radii = default)
        => new(
            area,
            radii,
            new BackgroundTileImage.Gradient(gradient),
            new BackgroundTiling(BackgroundTileAxis.Single(area.X, area.Width), BackgroundTileAxis.Single(area.Y, area.Height)));
}
