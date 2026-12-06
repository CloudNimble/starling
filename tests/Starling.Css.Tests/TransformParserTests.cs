// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Transforms;
using Starling.Css.Values;
using Starling.Spec;

namespace Starling.Css.Tests;

[Spec("css-transforms-2", "https://www.w3.org/TR/css-transforms-2/")]
[TestClass]
public sealed class TransformParserTests
{
    private static readonly TransformContext Box200x80 = new(200, 80, 16, 16);

    private static CssValue ParseValue(string property, string source)
    {
        var sheet = new CssParser("a{" + property + ":" + source + "}").ParseStyleSheet();
        var decl = ((StyleRule)sheet.Rules.Single()).Declarations.Single();
        return CssValueParser.Parse(decl.Value);
    }

    private static TransformList? Parse(string source)
        => TransformParser.TryParseList(ParseValue("transform", source), out var list) ? list : null;

    private static TransformMatrix Matrix(string source, TransformContext? context = null)
        => Parse(source)!.ToMatrix(context ?? TransformContext.Empty);

    [TestMethod]
    public void None_is_a_keyword_not_a_list()
    {
        var value = ParseValue("transform", "none");
        TransformParser.IsNone(value).Should().BeTrue();
        TransformParser.AsList(value).Should().BeNull();
    }

    [TestMethod]
    [DataRow("translate(10px, 20px)", "matrix(1, 0, 0, 1, 10, 20)")]
    [DataRow("translate(15px)", "matrix(1, 0, 0, 1, 15, 0)")]
    [DataRow("translateX(8px)", "matrix(1, 0, 0, 1, 8, 0)")]
    [DataRow("translateY(8px)", "matrix(1, 0, 0, 1, 0, 8)")]
    [DataRow("scale(2)", "matrix(2, 0, 0, 2, 0, 0)")]
    [DataRow("scale(2, 0.5)", "matrix(2, 0, 0, 0.5, 0, 0)")]
    [DataRow("scale(50%)", "matrix(0.5, 0, 0, 0.5, 0, 0)")]
    [DataRow("matrix(1, 2, 3, 4, 5, 6)", "matrix(1, 2, 3, 4, 5, 6)")]
    [DataRow("translate(10px, 20px) scale(2)", "matrix(2, 0, 0, 2, 10, 20)")]
    [DataRow("translateZ(5px)", "matrix3d(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 5, 1)")]
    [DataRow("scale3d(2, 3, 4)", "matrix3d(2, 0, 0, 0, 0, 3, 0, 0, 0, 0, 4, 0, 0, 0, 0, 1)")]
    [DataRow("perspective(100px)", "matrix3d(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, -0.01, 0, 0, 0, 1)")]
    [DataRow("perspective(none)", "matrix(1, 0, 0, 1, 0, 0)")]
    [DataRow("matrix3d(1,0,0,0, 0,1,0,0, 0,0,1,0, 7,8,0,1)", "matrix(1, 0, 0, 1, 7, 8)")]
    public void Functions_compose_to_the_expected_matrix(string source, string expected)
    {
        Matrix(source).ToCssString().Should().Be(expected);
    }

    [TestMethod]
    public void Percentages_resolve_against_the_reference_box()
    {
        Matrix("translate(50%, 25%)", Box200x80).ToCssString().Should().Be("matrix(1, 0, 0, 1, 100, 20)");
        Matrix("translate3d(50%, 50%, 2px)", Box200x80).M43.Should().Be(2);
        Parse("translate(50%, 25%)")!.NeedsContext.Should().BeTrue();
    }

    [TestMethod]
    public void Rotations_accept_every_angle_unit()
    {
        Matrix("rotate(90deg)").M11.Should().BeApproximately(0, 1e-9);
        Matrix("rotate(0.5turn)").M11.Should().BeApproximately(-1, 1e-9);
        Matrix("rotate(200grad)").M11.Should().BeApproximately(-1, 1e-9);
        Matrix("rotate(3.14159rad)").M11.Should().BeApproximately(-1, 1e-4);
        Matrix("rotate(0)").IsIdentity.Should().BeTrue();
    }

    [TestMethod]
    public void RotateX_turns_y_into_z()
    {
        var m = Matrix("rotateX(90deg)");
        m.M22.Should().BeApproximately(0, 1e-9);
        m.M23.Should().BeApproximately(1, 1e-9);
        Matrix("rotate3d(1, 0, 0, 90deg)").Should().Be(m);
    }

    [TestMethod]
    public void Skew_one_argument_skews_only_x()
    {
        var m = Matrix("skew(45deg)");
        m.M21.Should().BeApproximately(1, 1e-9);
        m.M12.Should().Be(0);
    }

    [TestMethod]
    [DataRow("scale(2) bogus(1)")]
    [DataRow("matrix(1, 2, 3)")]
    [DataRow("rotate(10deg, 20deg)")]
    [DataRow("rotate(10px)")]
    [DataRow("translateZ(10%)")]
    [DataRow("perspective(-1px)")]
    [DataRow("translate(10px 20px)")]
    [DataRow("rotate3d(1, 0, 0)")]
    public void Invalid_lists_do_not_parse(string source)
    {
        Parse(source).Should().BeNull();
        TransformParser.IsValidDeclaration(PropertyId.Transform, ParseValue("transform", source)).Should().BeFalse();
    }

    [TestMethod]
    [DataRow("10px", "10px")]
    [DataRow("10px 0", "10px")]
    [DataRow("10px 20% 0px", "10px 20%")]
    [DataRow("0 0 3px", "0px 0px 3px")]
    public void Translate_serialises_without_trailing_zeros(string source, string expected)
    {
        TransformParser.TryParseTranslate(ParseValue("translate", source), out var value).Should().BeTrue();
        value!.ToString().Should().Be(expected);
    }

    [TestMethod]
    [DataRow("2", "2")]
    [DataRow("2 2", "2")]
    [DataRow("2 3", "2 3")]
    [DataRow("50%", "0.5")]
    [DataRow("1 2 3", "1 2 3")]
    [DataRow("2 2 1", "2")]
    public void Scale_serialises_in_shortest_form(string source, string expected)
    {
        TransformParser.TryParseScale(ParseValue("scale", source), out var value).Should().BeTrue();
        value!.ToString().Should().Be(expected);
    }

    [TestMethod]
    [DataRow("45deg", "45deg")]
    [DataRow("z 45deg", "45deg")]
    [DataRow("45deg x", "x 45deg")]
    [DataRow("y 1turn", "y 360deg")]
    [DataRow("1 2 3 10deg", "1 2 3 10deg")]
    public void Rotate_serialises_axis_keywords(string source, string expected)
    {
        TransformParser.TryParseRotate(ParseValue("rotate", source), out var value).Should().BeTrue();
        value!.ToString().Should().Be(expected);
    }

    [TestMethod]
    [DataRow("translate(10px, 0) rotate(30deg) scale(2, 1.5) skewX(10deg)")]
    [DataRow("rotateY(40deg) translateZ(20px) scale3d(1, 2, 0.5)")]
    [DataRow("perspective(300px) rotateX(20deg)")]
    public void Decomposition_round_trips_at_the_endpoints(string source)
    {
        var m = Matrix(source);
        var identity = TransformMatrix.Identity;

        MatrixDecomposition.TryInterpolate(identity, m, 1, out var end).Should().BeTrue();
        MatrixDecomposition.TryInterpolate(m, identity, 0, out var start).Should().BeTrue();

        AssertClose(end, m);
        AssertClose(start, m);
    }

    [TestMethod]
    public void Decomposition_rotates_the_short_way_halfway()
    {
        MatrixDecomposition.TryInterpolate(TransformMatrix.Identity, Matrix("rotate(90deg)"), 0.5, out var mid).Should().BeTrue();
        AssertClose(mid, Matrix("rotate(45deg)"));

        MatrixDecomposition.TryInterpolate(TransformMatrix.Identity, Matrix("rotateY(90deg)"), 0.5, out var mid3d).Should().BeTrue();
        AssertClose(mid3d, Matrix("rotateY(45deg)"));
    }

    [TestMethod]
    public void Singular_matrices_do_not_decompose()
    {
        MatrixDecomposition.TryInterpolate(TransformMatrix.Identity, Matrix("scale(0)"), 0.5, out _).Should().BeFalse();
    }

    [TestMethod]
    public void A_flattening_3D_matrix_does_not_decompose()
    {
        MatrixDecomposition.TryInterpolate(TransformMatrix.Identity, Matrix("scale3d(1, 1, 0)"), 0.5, out _).Should().BeFalse();
    }

    [TestMethod]
    public void Back_face_shows_only_for_a_turn_away_from_the_viewer()
    {
        Matrix("rotateY(180deg)").IsBackFaceShowing.Should().BeTrue();
        Matrix("rotateX(120deg)").IsBackFaceShowing.Should().BeTrue();
        Matrix("rotateY(60deg)").IsBackFaceShowing.Should().BeFalse();
        Matrix("scaleX(-1)").IsBackFaceShowing.Should().BeFalse();
        Matrix("perspective(100px) rotateY(80deg)").IsBackFaceShowing.Should().BeFalse();
    }

    [TestMethod]
    public void Unprojection_inverts_a_perspective_plane()
    {
        var m = Matrix("perspective(200px) rotateX(45deg)");
        var (x, y, w) = m.ProjectPoint(30, -20);
        w.Should().BePositive();

        m.TryUnprojectPoint(x, y, out var lx, out var ly).Should().BeTrue();

        lx.Should().BeApproximately(30, 1e-9);
        ly.Should().BeApproximately(-20, 1e-9);
    }

    private static void AssertClose(TransformMatrix actual, TransformMatrix expected)
    {
        var a = actual.ToArray();
        var e = expected.ToArray();
        for (var i = 0; i < 16; i++)
        {
            a[i].Should().BeApproximately(e[i], 1e-9, "element {0} of {1}", i, expected);
        }
    }
}
