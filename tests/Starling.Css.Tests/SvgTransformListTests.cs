// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Svg;
using Starling.Spec;

namespace Starling.Css.Tests;

[TestClass]
[Spec("svg2", "https://svgwg.org/svg2-draft/coords.html#TransformProperty", "8.5")]
public sealed class SvgTransformListTests
{
    [SpecFact]
    public void Transform_functions_parse_to_their_types_and_matrices()
    {
        var list = SvgTransformList.ParseTransformList(" matrix(1 2 3 4 5 6),translate(7) scale(2,3)rotate(90 1 1) skewX(45) skewY(0)");

        list.Should().NotBeNull();
        list!.Select(t => t.Type).Should().Equal(
            SvgTransformType.Matrix, SvgTransformType.Translate, SvgTransformType.Scale,
            SvgTransformType.Rotate, SvgTransformType.SkewX, SvgTransformType.SkewY);
        list[0].Should().Match<SvgTransformValue>(t => t.A == 1 && t.B == 2 && t.C == 3 && t.D == 4 && t.E == 5 && t.F == 6);
        list[1].E.Should().Be(7);
        list[1].F.Should().Be(0);
        list[2].D.Should().Be(3);
        list[3].E.Should().BeApproximately(2, 1e-9);
        list[3].F.Should().BeApproximately(0, 1e-9);
        list[4].C.Should().BeApproximately(1, 1e-9);
    }

    [SpecFact]
    [DataRow("translate(1")]
    [DataRow("translate()")]
    [DataRow("rotate(1 2)")]
    [DataRow("matrix(1 2 3 4 5)")]
    [DataRow("scale(1,)")]
    [DataRow("spin(1)")]
    [DataRow("translate(1px)")]
    [DataRow("matrix(1 2 3 4 5 6 7)")]
    public void Invalid_transform_lists_do_not_parse(string text) =>
        SvgTransformList.ParseTransformList(text).Should().BeNull();

    [SpecFact]
    public void Transform_lists_of_hostile_length_parse_without_recursion()
    {
        string text = string.Concat(Enumerable.Repeat("translate(1 2) ", 100_000));
        SvgTransformList.ParseTransformList(text).Should().HaveCount(100_000);
    }

    [SpecFact]
    public void Transforms_serialize_by_function_type()
    {
        SvgTransformValue.Translate(1, 2).Serialize().Should().Be("translate(1 2)");
        SvgTransformValue.Rotate(30, 0, 0).Serialize().Should().Be("rotate(30)");
        SvgTransformValue.Rotate(30, 4, 5).Serialize().Should().Be("rotate(30 4 5)");
        SvgTransformValue.Identity.Serialize().Should().Be("matrix(1 0 0 1 0 0)");
    }

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/shapes.html#DataTypePoints", "10.10")]
    public void Points_keep_the_pairs_before_an_error()
    {
        SvgPointList.ParsePoints("1,2 3 4").Should().Equal((1d, 2d), (3d, 4d));
        SvgPointList.ParsePoints("1,2 3").Should().Equal((1d, 2d));
        SvgPointList.ParsePoints("1,2 x 3,4").Should().Equal((1d, 2d));
        SvgPointList.ParsePoints(null).Should().BeEmpty();
        SvgPointList.ParsePoints(string.Join(' ', Enumerable.Repeat("1,2", 100_000))).Should().HaveCount(100_000);
    }
}
