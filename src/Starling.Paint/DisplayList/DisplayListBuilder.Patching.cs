// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Dom;
using Starling.Layout;
using Starling.Layout.Box;
using Starling.Layout.Tree;
using Starling.Layout.Compositor;

namespace Starling.Paint.DisplayList;

public sealed partial class DisplayListBuilder
{
    // Set while building a list that RetainedDisplayList can patch: the
    // elements whose transform and effects may change before the next build.
    private PatchRecorder? _patches;

    /// <summary>True when <paramref name="property"/> changes only paint
    /// (<see cref="PropertyRegistry.ChangeOf"/>), and only the matrix of a
    /// transform bracket or the functions of a filter bracket, which a built
    /// list can take in place.</summary>
    public static bool IsPatchable(PropertyId property) => PropertyRegistry.ChangeOf(property) == PropertyChange.Paint
        && property is PropertyId.Transform or PropertyId.Translate or PropertyId.Rotate or PropertyId.Scale
            or PropertyId.TransformOrigin or PropertyId.Opacity or PropertyId.Filter;

    /// <summary>How one recorded element painted, which decides whether a later frame can reuse the list.</summary>
    internal abstract record EffectSlot(Box Box, double FrameX, double FrameY, bool StackingContext);

    /// <summary>Painted with no transform or filter bracket.</summary>
    private sealed record PlainSlot(Box Box, double FrameX, double FrameY, bool StackingContext)
        : EffectSlot(Box, FrameX, FrameY, StackingContext);

    /// <summary>Opacity 0 left the subtree out.</summary>
    private sealed record InvisibleSlot(Box Box, double FrameX, double FrameY, bool StackingContext)
        : EffectSlot(Box, FrameX, FrameY, StackingContext);

    /// <summary>The subtree paints nothing at any transform or opacity.</summary>
    private sealed record EmptySlot(Box Box, double FrameX, double FrameY, bool StackingContext)
        : EffectSlot(Box, FrameX, FrameY, StackingContext);

    /// <summary>The subtree paints inside a transform bracket, a filter bracket, or both.</summary>
    private sealed record BracketSlot(Box Box, double FrameX, double FrameY, bool StackingContext,
        PushTransform? Transform, PushFilter? Filter, bool NonOpacityFilter)
        : EffectSlot(Box, FrameX, FrameY, StackingContext);

    private sealed class PatchRecorder(IReadOnlySet<Element> elements)
    {
        public IReadOnlySet<Element> Elements { get; } = elements;

        public Dictionary<Element, EffectSlot> Slots { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>False once an element painted in a way a patch cannot follow.</summary>
        public bool Patchable { get; private set; } = true;

        public bool Records(Box box) => Patchable && box.Element is { } element && Elements.Contains(element);

        public void Record(EffectSlot slot)
        {
            if (!Slots.TryAdd(slot.Box.Element!, slot))
            {
                Patchable = false;
            }
        }

        public void Refuse() => Patchable = false;
    }

    /// <summary>A viewport build, as the public build does,
    /// recording how <paramref name="elements"/> painted so that
    /// <paramref name="patchable"/> can move them later; null when one painted
    /// in a way a patch cannot follow, or when <paramref name="elements"/> is null.</summary>
    internal DisplayList BuildPatchable(BlockBox root, Rect? viewport, Func<Box, ComputedStyle?> styleOf, IImageResolver? images,
        Func<Element, (double X, double Y)>? scrollOffsets, Rect? canvasRect, Func<Element, (double X, double Y)>? stickyShifts,
        IReadOnlySet<Element>? elements, out Patchable? patchable)
    {
        _patches = elements is null ? null : new PatchRecorder(elements);
        try
        {
            var list = Build(root, viewport, styleOf, images, scrollOffsets, canvasRect, stickyShifts);
            patchable = _patches is { Patchable: true } recorder ? new Patchable(list, recorder.Slots) : null;
            return list;
        }
        finally
        {
            _patches = null;
        }
    }

    /// <summary>A built list and what a frame may change in place.</summary>
    internal sealed class Patchable
    {
        private readonly Dictionary<Element, EffectSlot> _slots;
        private readonly Dictionary<DisplayItem, int> _indices;

        internal Patchable(DisplayList list, Dictionary<Element, EffectSlot> slots)
        {
            List = list;
            _slots = slots;
            _indices = new Dictionary<DisplayItem, int>(ReferenceEqualityComparer.Instance);
            foreach (var slot in slots.Values)
            {
                if (slot is BracketSlot bracket)
                {
                    if (bracket.Transform is { } t)
                    {
                        _indices[t] = -1;
                    }

                    if (bracket.Filter is { } f)
                    {
                        _indices[f] = -1;
                    }
                }
            }

            for (var i = 0; i < list.Items.Count; i++)
            {
                if (_indices.ContainsKey(list.Items[i]))
                {
                    _indices[list.Items[i]] = i;
                }
            }
        }

        public DisplayList List { get; }

        /// <summary>Writes the transforms and filters at <paramref name="styleOf"/>
        /// of the elements the list was built to patch into the list.
        /// <paramref name="changing"/> are the elements whose styles may differ
        /// from the last frame's. False, with the list unchanged, when one of
        /// them was not built to patch, or an element would now paint with other
        /// brackets, another stacking order, or a 3D or perspective map.</summary>
        public bool TryPatch(IReadOnlySet<Element> changing, Func<Box, ComputedStyle?> styleOf)
        {
            foreach (var element in changing)
            {
                if (!_slots.ContainsKey(element))
                {
                    return false;
                }
            }

            // An element that stopped animating takes its own style again. A
            // perspective leaves the plane z = 0 in place, so a matrix that can
            // patch does not depend on the scroll offset that moves its origin.
            var inputs = new TransformInputs(b => styleOf(b) ?? b.Style, ScrollOffsets: null);
            var pending = _pending;
            pending.Clear();
            foreach (var slot in _slots.Values)
            {
                if (!TryPatchSlot(slot, styleOf, inputs, pending))
                {
                    pending.Clear();
                    return false;
                }
            }

            foreach (var (index, item) in pending)
            {
                List.Replace(index, item);
            }

            pending.Clear();
            return true;
        }

        private readonly List<(int Index, DisplayItem Item)> _pending = [];

        private bool TryPatchSlot(EffectSlot slot, Func<Box, ComputedStyle?> styleOf, TransformInputs inputs, List<(int, DisplayItem)> pending)
        {
            var box = slot.Box;
            var style = styleOf(box) ?? box.Style;
            if (style is null || StackingOrder.IsStackingContext(box, style, zIndex: null) != slot.StackingContext
                || BoxTransform.IsBackFaceHidden(box, inputs) || BoxTransform.EstablishesThreeDContext(box, inputs))
            {
                return false;
            }

            Css.Values.Matrix2D? matrix = null;
            if (BoxTransform.TryGetMatrix(box, inputs, slot.FrameX, slot.FrameY) is { } effective)
            {
                if (!effective.IsAffineOnPlane)
                {
                    return false;
                }

                if (effective.ToAffineOnPlane() is { IsIdentity: false } affine)
                {
                    matrix = affine;
                }
            }

            var opacity = OpacityOf(style);
            var filters = TryGetFilterFunctions(box, styleOf);
            if (opacity is > 0 and < 1)
            {
                var opacityFn = new FilterFunction(FilterFunctionKind.Opacity, opacity);
                filters = filters is null ? [opacityFn] : [.. filters, opacityFn];
            }

            switch (slot)
            {
                case EmptySlot:
                    return true;
                case InvisibleSlot:
                    return opacity <= 0;
                case PlainSlot:
                    return opacity > 0 && matrix is null && filters is null;
                case BracketSlot bracket:
                    if (opacity <= 0 || (bracket.Transform is null) != (matrix is null) || (bracket.Filter is null) != (filters is null)
                        || HasNonOpacityFilter(filters) != bracket.NonOpacityFilter)
                    {
                        return false;
                    }

                    if (bracket.Transform is { } transform)
                    {
                        if (_indices[transform] is not (>= 0 and var t))
                        {
                            return false;
                        }

                        pending.Add((t, new PushTransform(matrix!.Value)));
                    }

                    if (bracket.Filter is { } filter)
                    {
                        if (_indices[filter] is not (>= 0 and var f))
                        {
                            return false;
                        }

                        pending.Add((f, new PushFilter(filter.Bounds, filters!)));
                    }

                    return true;
                default:
                    return false;
            }
        }
    }
}
