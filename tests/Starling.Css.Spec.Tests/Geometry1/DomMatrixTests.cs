// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Geometry;
using Starling.Dom;

namespace Starling.Css.Spec.Tests.Geometry1;

[TestClass]
[Spec("geometry", "https://drafts.csswg.org/geometry/")]
[SpecImplementedCategory]
public sealed class DomMatrixTests
{
    private static DomMatrix Parse(string text) =>
        AbstractMatrix.TryParse(text, out var matrix) ? new DomMatrix(matrix) : throw new AssertFailedException($"'{text}' did not parse.");

    private static DomMatrix FromValues(params double[] values) =>
        AbstractMatrix.TryFromSequence(values, out var matrix) ? new DomMatrix(matrix) : throw new AssertFailedException("Wrong length.");

    private static DomMatrixInit Init() => new()
    {
        M13 = 0,
        M14 = 0,
        M23 = 0,
        M24 = 0,
        M31 = 0,
        M32 = 0,
        M33 = 1,
        M34 = 0,
        M43 = 0,
        M44 = 1,
    };

    [Spec("geometry", "https://drafts.csswg.org/geometry/#parse-a-string-into-an-abstract-matrix", "6.2")]
    [SpecFact]
    public void Transform_list_multiplies_functions_left_to_right()
    {
        var m = Parse("translate(10px, 20px) rotate(90deg) scale(2, 3)");

        m.Is2D.Should().BeTrue();
        m.A.Should().BeApproximately(0, 1e-12);
        m.B.Should().BeApproximately(2, 1e-12);
        m.C.Should().BeApproximately(-3, 1e-12);
        m.D.Should().BeApproximately(0, 1e-12);
        m.E.Should().Be(10);
        m.F.Should().Be(20);
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#parse-a-string-into-an-abstract-matrix", "6.2")]
    [SpecFact]
    public void Transform_list_accepts_absolute_units_none_and_the_empty_string()
    {
        Parse("translateX(1in) translateY(1cm)").E.Should().Be(96);
        Parse("translateX(1in) translateY(2.54cm)").F.Should().BeApproximately(96, 1e-9);
        Parse("none").IsIdentity.Should().BeTrue();
        Parse("").IsIdentity.Should().BeTrue();
        Parse("rotate(0) skewX(0)").IsIdentity.Should().BeTrue();
        Parse("scale(50%)").A.Should().Be(0.5);
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#parse-a-string-into-an-abstract-matrix", "6.2")]
    [SpecFact]
    public void Transform_list_fails_for_relative_lengths_keywords_and_bad_grammar()
    {
        string[] invalid =
        [
            "translate(1em)", "translateX(10vw)", "translate(10%)", "translate3d(10%, 0, 0)", "translateZ(1rem)",
            "inherit", "initial", "auto", " ", "scale(2) bogus(1)", "scale(2), scale(3)", "scale()", "translate(1px 2px)",
            "matrix(1, 0, 0, 1, 0)", "matrix3d(1, 0, 0, 0)", "rotate(10px)", "perspective(-1px)",
            "matrix(100%, 0, 0, 100%, 0, 0)",
        ];

        foreach (string text in invalid)
        {
            AbstractMatrix.TryParse(text, out _).Should().BeFalse(text);
        }
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#parse-a-string-into-an-abstract-matrix", "6.2")]
    [SpecFact]
    public void Three_dimensional_functions_clear_the_2D_flag()
    {
        string[] threeD =
        [
            "translate3d(0, 0, 0)", "translateZ(0)", "scale3d(1, 1, 1)", "scaleZ(1)", "rotate3d(0, 0, 1, 0deg)",
            "rotateX(0)", "rotateY(0)", "rotateZ(0)", "perspective(none)", "matrix3d(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1)",
        ];

        foreach (string text in threeD)
        {
            Parse(text).Is2D.Should().BeFalse(text);
        }

        var m = Parse("translate3d(1px, 2px, 3px) scale3d(2, 50%, 4)");
        new[] { m.M11, m.M22, m.M33, m.M41, m.M42, m.M43 }.Should().Equal(2, 0.5, 4, 1, 2, 3);
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#parse-a-string-into-an-abstract-matrix", "6.2")]
    [SpecFact]
    public void Perspective_and_rotateX_follow_the_CSS_Transforms_matrices()
    {
        Parse("perspective(100px)").M34.Should().Be(-0.01);
        // CSS Transforms 2 § 12.2: a depth below 1px is treated as 1px.
        Parse("perspective(0)").M34.Should().Be(-1);

        var m = Parse("rotateX(90deg)");
        m.M22.Should().BeApproximately(0, 1e-12);
        m.M23.Should().BeApproximately(1, 1e-12);
        m.M32.Should().BeApproximately(-1, 1e-12);
        m.M33.Should().BeApproximately(0, 1e-12);
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#matrix-validate-and-fixup", "6.1")]
    [SpecFact]
    public void Validate_and_fixup_fills_elements_from_aliases_and_infers_2D()
    {
        (Init() with { A = 2, E = 5, M42 = 6 }).TryValidateAndFixup(out var matrix, out _).Should().BeTrue();
        var m = new DomMatrix(matrix!);
        new[] { m.M11, m.M12, m.M21, m.M22, m.M41, m.M42 }.Should().Equal(2, 0, 0, 1, 5, 6);
        m.Is2D.Should().BeTrue();

        (Init() with { M34 = double.NaN }).TryValidateAndFixup(out var nan, out _).Should().BeTrue();
        nan!.Is2D.Should().BeFalse();

        (Init() with { A = double.NaN, M11 = double.NaN, D = 0, M22 = -0.0 }).TryValidateAndFixup(out _, out _).Should().BeTrue();
        (Init() with { B = 1, M12 = 2 }).TryValidateAndFixup(out _, out string? error).Should().BeFalse();
        error.Should().Contain("m12");
        (Init() with { Is2D = true, M44 = 2 }).TryValidateAndFixup(out _, out _).Should().BeFalse();
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dom-dommatrix-invertself", "6.6")]
    [SpecFact]
    public void Invert_gives_the_inverse_or_NaN_and_3D()
    {
        var m = Parse("translate3d(1px, 2px, 3px) rotate3d(1, 1, 0, 30deg) scale3d(2, 3, 4)");
        var inverse = m.Inverse();
        AbstractMatrix.TryFromSequence(inverse.ToFloat64Array(), out var inverseInput).Should().BeTrue();
        var product = m.Multiply(inverseInput!).ToFloat64Array();

        inverse.Is2D.Should().BeFalse();
        product.Should().Equal(AbstractMatrix.Identity.Elements.ToArray(), (actual, expected) => Math.Abs(actual - expected) < 1e-12);

        var singular = FromValues(1, 2, 2, 4, 0, 0).InvertSelf();
        singular.Is2D.Should().BeFalse();
        double.IsNaN(singular.M11).Should().BeTrue();
        double.IsNaN(singular.M44).Should().BeTrue();
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dom-dommatrixreadonly-transformpoint", "6.5")]
    [SpecFact]
    public void TransformPoint_multiplies_the_point_as_a_column_vector()
    {
        var p = Parse("translate(5px, 6px) scale(2)").TransformPoint(new DomPointInit(1, 2, 3, 1));

        new[] { p.X, p.Y, p.Z, p.W }.Should().Equal(7, 10, 3, 1);
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dommatrixreadonly-stringification-behavior", "6.5")]
    [SpecFact]
    public void Stringify_uses_ECMAScript_number_text()
    {
        FromValues(0.1, 1e21, 1e-7, -0.0, 5e-324, 1.5e300).Stringify()
            .Should().Be("matrix(0.1, 1e+21, 1e-7, 0, 5e-324, 1.5e+300)");
        FromValues(123456789012345680000d, 0.000001, 1234.5678, -2, 100, 1e-6 / 3).Stringify()
            .Should().Be("matrix(123456789012345680000, 0.000001, 1234.5678, -2, 100, 3.333333333333333e-7)");
        Parse("translateZ(2px)").Stringify().Should().Be("matrix3d(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 2, 1)");

        var act = () => FromValues(double.PositiveInfinity, 0, 0, 1, 0, 0).Stringify();
        act.Should().Throw<DomException>().Which.Name.Should().Be("InvalidStateError");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dom-dommatrix-setmatrixvalue", "6.6")]
    [SpecFact]
    public void SetMatrixValue_replaces_elements_and_the_2D_flag()
    {
        var m = Parse("translateZ(5px)");
        m.SetMatrixValue("scale(2)").Should().BeSameAs(m);
        m.Is2D.Should().BeTrue();
        m.A.Should().Be(2);
        m.M43.Should().Be(0);

        var act = () => m.SetMatrixValue("translate(1em)");
        act.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError");
    }
}
