// SPDX-License-Identifier: Apache-2.0
using Starling.Layout.Tree;
using Starling.Css.Cascade;
using Starling.Dom;
using Starling.Layout;
using Starling.Layout.Box;

namespace Starling.Paint.DisplayList;

/// <summary>
/// The display list of the last frame, which the next frame takes with new
/// transforms, opacities and filters when only those change on known elements.
/// </summary>
public sealed class RetainedDisplayList
{
    private DisplayListBuilder.Patchable? _patchable;
    private object? _builtFor;

    /// <summary>Drops the last list and the boxes it was built from, so the next frame builds again.</summary>
    public void Clear()
    {
        _patchable = null;
        _builtFor = null;
    }

    /// <summary>
    /// The display list for a frame of <paramref name="root"/>.
    /// <paramref name="inputs"/> identifies everything but the styles that the
    /// list was built from: the layout version, viewport, scroll offsets and
    /// images. When it equals the last frame's and <paramref name="changing"/>
    /// names the elements whose styles changed since, each only in properties
    /// <see cref="DisplayListBuilder.IsPatchable"/> accepts, the last list is
    /// patched in place. Otherwise the list is built again. Null
    /// <paramref name="changing"/> means any style may have changed.
    /// </summary>
    /// <remarks>The returned list is the one the next frame patches, so read
    /// it before asking for the next frame.</remarks>
    public DisplayList Frame(
        object inputs,
        IReadOnlySet<Element>? changing,
        BlockBox root,
        Rect? viewport,
        Func<Box, ComputedStyle?> styleOf,
        IImageResolver? images = null,
        Func<Element, (double X, double Y)>? scrollOffsets = null,
        Rect? canvasRect = null,
        Func<Element, (double X, double Y)>? stickyShifts = null,
        CancellationToken abort = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(styleOf);
        if (changing is not null && _patchable is { } patchable && Equals(_builtFor, inputs)
            && patchable.TryPatch(changing, styleOf, scrollOffsets))
        {
            return patchable.List;
        }

        var builder = new DisplayListBuilder(abort);
        var list = builder.BuildPatchable(root, viewport, styleOf, images, scrollOffsets, canvasRect, stickyShifts, changing, out _patchable);
        _builtFor = changing is null ? null : inputs;
        return list;
    }
}
