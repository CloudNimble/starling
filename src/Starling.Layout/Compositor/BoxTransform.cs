// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Transforms;
using Starling.Css.Values;
using Starling.Layout.Block;

namespace Starling.Layout.Compositor;

/// <summary>
/// The transform a box paints and hit-tests through: CSS Transforms 2
/// "current transformation matrix" with the parent's <c>perspective</c>.
/// Painting, hit testing and geometry queries all read this one matrix.
/// </summary>
public static class BoxTransform
{
    /// <summary>
    /// The effective matrix of <paramref name="box"/> in its own coordinates,
    /// whose origin is the top-left of its border box: the parent's
    /// perspective, then <c>T(origin) × translate × rotate × scale ×
    /// transform × T(-origin)</c>. Null when nothing transforms the box: no
    /// transform property is set, the box has no area, or the product is the
    /// identity. Anonymous blocks and text runs are never transformed: a text
    /// run carries its element's style but paints inside its element's transform.
    /// </summary>
    public static TransformMatrix? TryGetLocalMatrix(Box.Box box, TransformInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(inputs);
        if ((box.Frame.Width <= 0 && box.Frame.Height <= 0)
            || box.Kind is Box.BoxKind.AnonymousBlock
            || box is Box.TextBox { IsPlaceholder: false })
        {
            return null;
        }

        if (inputs.StyleOf(box) is not { } style || !HasTransformProperty(style))
        {
            return null;
        }

        var matrix = OwnMatrix(box, style);
        if (ParentPerspective(box, inputs) is { } perspective)
        {
            matrix = perspective.Multiply(matrix);
        }

        return matrix.IsIdentity ? null : matrix;
    }

    /// <summary>
    /// <see cref="TryGetLocalMatrix"/> in the coordinates of the box's
    /// parent space, for a box whose border box starts at
    /// (<paramref name="frameX"/>, <paramref name="frameY"/>).
    /// </summary>
    public static TransformMatrix? TryGetMatrix(Box.Box box, TransformInputs inputs, double frameX, double frameY)
        => TryGetLocalMatrix(box, inputs) is { } local ? local.About(frameX, frameY) : null;

    /// <summary>
    /// True when any of <c>transform</c>, <c>translate</c>, <c>rotate</c> or
    /// <c>scale</c> holds a value other than <c>none</c>.
    /// </summary>
    public static bool HasTransformProperty(ComputedStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return TransformParser.AsList(style.Get(PropertyId.Transform)) is not null
            || TransformParser.AsTranslate(style.Get(PropertyId.Translate)) is not null
            || TransformParser.AsRotate(style.Get(PropertyId.Rotate)) is not null
            || TransformParser.AsScale(style.Get(PropertyId.Scale)) is not null;
    }

    /// <summary>True when <c>backface-visibility: hidden</c> applies to the box.</summary>
    public static bool HidesBackface(ComputedStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return style.Get(PropertyId.BackfaceVisibility) is CssKeyword { Name: var name }
            && name.Equals("hidden", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when the box has <c>backface-visibility: hidden</c> and its
    /// accumulated 3D matrix turns its back to the viewer. The matrix
    /// accumulates through ancestors with <c>transform-style: preserve-3d</c>.
    /// </summary>
    public static bool IsBackFaceHidden(Box.Box box, TransformInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.StyleOf(box) is not { } style || !HidesBackface(style))
        {
            return false;
        }

        var accumulated = TryGetLocalMatrix(box, inputs) ?? TransformMatrix.Identity;
        var current = box;
        while (ElementParent(current, out var offsetX, out var offsetY) is { } parent
            && inputs.StyleOf(parent) is { } parentStyle && PreservesThreeD(parentStyle))
        {
            accumulated = accumulated.About(offsetX, offsetY);
            if (TryGetLocalMatrix(parent, inputs) is { } parentMatrix)
            {
                accumulated = parentMatrix.Multiply(accumulated);
            }

            current = parent;
        }

        return accumulated.IsBackFaceShowing;
    }

    /// <summary>True when <c>transform-style: preserve-3d</c> applies to the box.</summary>
    public static bool PreservesThreeD(ComputedStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return style.Get(PropertyId.TransformStyle) is CssKeyword { Name: var name }
            && name.Equals("preserve-3d", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The reference box of <c>transform-box</c> as an offset from the border
    /// box and a size. CSS boxes map <c>fill-box</c> to the content box and
    /// <c>stroke-box</c> and <c>view-box</c> to the border box.
    /// </summary>
    public static (double X, double Y, double Width, double Height) ReferenceBox(Box.Box box, ComputedStyle style)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(style);
        var kind = style.Get(PropertyId.TransformBox) is CssKeyword { Name: var name } ? name.ToLowerInvariant() : "view-box";
        if (kind is "content-box" or "fill-box")
        {
            var left = box.Border.Left + box.Padding.Left;
            var top = box.Border.Top + box.Padding.Top;
            var right = box.Border.Right + box.Padding.Right;
            var bottom = box.Border.Bottom + box.Padding.Bottom;
            return (left, top, Math.Max(0, box.Frame.Width - left - right), Math.Max(0, box.Frame.Height - top - bottom));
        }

        return (0, 0, box.Frame.Width, box.Frame.Height);
    }

    /// <summary>The used <see cref="TransformContext"/> for the box's reference box.</summary>
    public static TransformContext Context(Box.Box box, ComputedStyle style)
    {
        var (_, _, width, height) = ReferenceBox(box, style);
        return new TransformContext(width, height);
    }

    private static TransformMatrix OwnMatrix(Box.Box box, ComputedStyle style)
    {
        var (refX, refY, width, height) = ReferenceBox(box, style);
        var context = Context(box, style);
        var (originX, originY, originZ) = ResolveOrigin(style.Get(PropertyId.TransformOrigin), width, height);
        originX += refX;
        originY += refY;

        var matrix = TransformMatrix.Translate(originX, originY, originZ);
        if (TransformParser.AsTranslate(style.Get(PropertyId.Translate)) is { } translate)
        {
            matrix = matrix.Multiply(translate.ToMatrix(context));
        }

        if (TransformParser.AsRotate(style.Get(PropertyId.Rotate)) is { } rotate)
        {
            matrix = matrix.Multiply(rotate.ToMatrix());
        }

        if (TransformParser.AsScale(style.Get(PropertyId.Scale)) is { } scale)
        {
            matrix = matrix.Multiply(scale.ToMatrix());
        }

        if (TransformParser.AsList(style.Get(PropertyId.Transform)) is { } list)
        {
            matrix = matrix.Multiply(list.ToMatrix(context));
        }

        return matrix.Multiply(TransformMatrix.Translate(-originX, -originY, -originZ));
    }

    /// <summary>
    /// CSS Transforms 2 §6: the containing element's <c>perspective</c> about
    /// its <c>perspective-origin</c>, in the child's coordinates. Anonymous
    /// boxes between the two pass the offset through. A scroll container
    /// moves its children by its scroll offset but keeps the origin on its
    /// own border box.
    /// </summary>
    private static TransformMatrix? ParentPerspective(Box.Box box, TransformInputs inputs)
    {
        var parent = ElementParent(box, out var offsetX, out var offsetY);
        if (parent is null || inputs.StyleOf(parent) is not { } style || style.Get(PropertyId.Perspective) is not CssLength depth)
        {
            return null;
        }

        var px = TransformContext.ToPx(depth);
        if (px < 0)
        {
            return null;
        }

        if (inputs.ScrollOffsets is { } scrollOffsets && parent.Element is { } scroller && ScrollsOverflow(style))
        {
            var (scrollX, scrollY) = scrollOffsets(scroller);
            offsetX -= scrollX;
            offsetY -= scrollY;
        }

        var (originX, originY, _) = ResolveOrigin(style.Get(PropertyId.PerspectiveOrigin), parent.Frame.Width, parent.Frame.Height);
        return TransformMatrix.Perspective(px).About(originX - offsetX, originY - offsetY);
    }

    private static bool ScrollsOverflow(ComputedStyle style)
        => IsScrollKeyword(style.Get(PropertyId.OverflowX)) || IsScrollKeyword(style.Get(PropertyId.OverflowY));

    private static bool IsScrollKeyword(CssValue? value)
        => value is CssKeyword { Name: var name }
            && (name.Equals("scroll", StringComparison.OrdinalIgnoreCase) || name.Equals("auto", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The nearest ancestor box with an element, and the offset of
    /// <paramref name="box"/>'s border box from that ancestor's border box.
    /// </summary>
    private static Box.Box? ElementParent(Box.Box box, out double offsetX, out double offsetY)
    {
        // A frame is relative to its parent's content box.
        offsetX = box.Frame.X;
        offsetY = box.Frame.Y;
        var parent = box.Parent;
        while (parent is not null)
        {
            offsetX += parent.Border.Left + parent.Padding.Left;
            offsetY += parent.Border.Top + parent.Padding.Top;
            if (parent is not { Element: null, Parent: not null })
            {
                break;
            }

            offsetX += parent.Frame.X;
            offsetY += parent.Frame.Y;
            parent = parent.Parent;
        }

        return parent;
    }

    /// <summary>
    /// Resolves <c>transform-origin</c> or <c>perspective-origin</c> to an
    /// offset within a reference box. Keyword pairs accept either axis order, a
    /// single value centres the other axis, and a third value is the z offset.
    /// The initial value and anything unrecognised resolve to the centre.
    /// </summary>
    internal static (double X, double Y, double Z) ResolveOrigin(CssValue? value, double width, double height)
    {
        if (value is CssValueList list && list.Values.Count > 0)
        {
            CssValue? xv = list.Values[0];
            CssValue? yv = list.Values.Count > 1 ? list.Values[1] : null;
            var z = list.Values.Count > 2 && list.Values[2] is CssLength zl ? BlockLayout.ToPx(zl) : 0;
            if (IsVerticalKeyword(xv) || IsHorizontalKeyword(yv))
            {
                (xv, yv) = (yv, xv);
            }

            return (ResolveAxis(xv, width), ResolveAxis(yv, height), z);
        }

        if (IsVerticalKeyword(value))
        {
            return (width * 0.5, ResolveAxis(value, height), 0);
        }

        return (ResolveAxis(value, width), height * 0.5, 0);
    }

    private static bool IsVerticalKeyword(CssValue? value)
        => value is CssKeyword { Name: "top" or "bottom" };

    private static bool IsHorizontalKeyword(CssValue? value)
        => value is CssKeyword { Name: "left" or "right" };

    private static double ResolveAxis(CssValue? value, double size)
        => value switch
        {
            CssLength len => BlockLayout.ToPx(len),
            CssPercentage pct => size * pct.Value / 100d,
            CssNumber n => n.Value,
            CssKeyword { Name: "left" or "top" } => 0,
            CssKeyword { Name: "right" or "bottom" } => size,
            _ => size * 0.5,
        };
}
