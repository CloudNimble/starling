// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Css.Geometry;
using Starling.Dom.Svg;

namespace Starling.Css.Svg;

/// <summary>
/// The SVG element members whose values are geometry objects. Starling.Dom
/// cannot see <c>DOMMatrix</c>, <c>DOMPoint</c> or <c>DOMRect</c>, so these
/// members live here. Each element keeps one object per member, as
/// [SameObject] requires.
/// </summary>
public static class SvgGeometryMembers
{
    private static readonly ConditionalWeakTable<SvgElement, SvgAnimatedTransformList> Transforms = new();
    private static readonly ConditionalWeakTable<SvgElement, SvgAnimatedRect> ViewBoxes = new();
    private static readonly ConditionalWeakTable<SvgElement, SvgPointList> PointLists = new();
    private static readonly ConditionalWeakTable<SvgElement, SvgPointList> AnimatedPointLists = new();

    extension(SvgGraphicsElement element)
    {
        public SvgAnimatedTransformList Transform => TransformList(element, "transform");
    }

    extension(SvgClipPathElement element)
    {
        public SvgAnimatedTransformList Transform => TransformList(element, "transform");
    }

    extension(SvgGradientElement element)
    {
        public SvgAnimatedTransformList GradientTransform => TransformList(element, "gradientTransform");
    }

    extension(SvgPatternElement element)
    {
        public SvgAnimatedTransformList PatternTransform => TransformList(element, "patternTransform");

        public SvgAnimatedRect ViewBox => ViewBox(element);
    }

    extension(SvgSvgElement element)
    {
        public SvgAnimatedRect ViewBox => ViewBox(element);

        public DomPoint CreateSVGPoint() => new(0, 0, 0, 1);

        public DomMatrix CreateSVGMatrix() => new(AbstractMatrix.Identity);

        public DomRect CreateSVGRect() => new(0, 0, 0, 0);

        public SvgTransform CreateSVGTransform() => new();

        /// <summary>A new detached matrix transform; the caller validated
        /// <paramref name="matrix"/> as a <c>DOMMatrix2DInit</c>.</summary>
        public SvgTransform CreateSVGTransformFromMatrix(AbstractMatrix matrix) => SvgTransformList.CreateSVGTransformFromMatrix(matrix);
    }

    extension(SvgSymbolElement element)
    {
        public SvgAnimatedRect ViewBox => ViewBox(element);
    }

    extension(SvgMarkerElement element)
    {
        public SvgAnimatedRect ViewBox => ViewBox(element);
    }

    extension(SvgViewElement element)
    {
        public SvgAnimatedRect ViewBox => ViewBox(element);
    }

    extension(SvgPolylineElement element)
    {
        public SvgPointList Points => Points(element);

        public SvgPointList AnimatedPoints => AnimatedPoints(element);
    }

    extension(SvgPolygonElement element)
    {
        public SvgPointList Points => Points(element);

        public SvgPointList AnimatedPoints => AnimatedPoints(element);
    }

    private static SvgAnimatedTransformList TransformList(SvgElement element, string name) =>
        Transforms.GetValue(element, e => new SvgAnimatedTransformList(e, name));

    private static SvgAnimatedRect ViewBox(SvgElement element) => ViewBoxes.GetValue(element, e => new SvgAnimatedRect(e));

    private static SvgPointList Points(SvgElement element) => PointLists.GetValue(element, e => new SvgPointList(e, readOnly: false));

    private static SvgPointList AnimatedPoints(SvgElement element) =>
        AnimatedPointLists.GetValue(element, e => new SvgPointList(e, readOnly: true));
}
