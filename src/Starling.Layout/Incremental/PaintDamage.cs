// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;

namespace Starling.Layout.Incremental;

/// <summary>A box that took a new style differing from <paramref name="Before"/> in paint
/// properties alone, so its frame and its subtree's frames did not move.</summary>
public readonly record struct PaintDamage(Box.Box Box, ComputedStyle Before)
{
    /// <summary>When set, the only part of the box that paints differently, in its border-box
    /// space; its style and subtree are unchanged.</summary>
    public Rect? Within { get; init; }
}
