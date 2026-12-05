// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.TypedOm;
using Starling.Dom;

namespace Starling.Css.Spec.Tests.CssTypedOm1;

[TestClass]
public sealed class CssTypedOmNumericTests
{
    private const string Spec = "https://drafts.css-houdini.org/css-typed-om-1/";

    private static CssUnitValue U(double value, string unit) => new(value, unit);

    [Spec("css-typed-om-1", Spec + "#numeric-typing", "4.3.2")]
    [SpecFact]
    public void Adding_a_length_and_a_percentage_gives_a_length_type_with_a_percent_hint()
    {
        var sum = new CssMathSum([U(1, "px"), U(10, "percent")]);

        sum.NumericType[CssNumericBaseType.Length].Should().Be(1);
        sum.NumericType[CssNumericBaseType.Percent].Should().Be(0);
        sum.NumericType.PercentHint.Should().Be(CssNumericBaseType.Length);
        sum.Stringify().Should().Be("calc(1px + 10%)");
    }

    [Spec("css-typed-om-1", Spec + "#numeric-typing", "4.3.2")]
    [SpecFact]
    public void Multiplying_lengths_adds_their_exponents_and_inverting_negates_them()
    {
        var area = U(2, "px").Mul([U(3, "em")]);
        area.NumericType[CssNumericBaseType.Length].Should().Be(2);

        var perLength = U(1, "number").Div([U(4, "px")]);
        perLength.NumericType[CssNumericBaseType.Length].Should().Be(-1);
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-add", "4.3.1")]
    [SpecFact]
    public void Add_of_same_unit_values_folds_and_mixed_units_build_a_sum()
    {
        var same = U(1, "px").Add([U(2, "px"), U(3, "px")]);
        same.Should().BeOfType<CssUnitValue>().Which.Value.Should().Be(6);

        var mixed = U(1, "px").Add([U(2, "em")]);
        mixed.Should().BeOfType<CssMathSum>().Which.Stringify().Should().Be("calc(1px + 2em)");

        // A sum on the left keeps its terms flat.
        mixed.Add([U(3, "vw")]).Stringify().Should().Be("calc(1px + 2em + 3vw)");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-sub", "4.3.1")]
    [SpecFact]
    public void Sub_negates_each_operand()
    {
        // Negating a unit value flips its sign; only other values get a negate node.
        U(1, "px").Sub([U(2, "em")]).Stringify().Should().Be("calc(1px + -2em)");
        U(1, "px").Sub([new CssMathSum([U(2, "em"), U(1, "vw")])]).Stringify().Should().Be("calc(1px - (2em + 1vw))");
        U(5, "px").Sub([U(2, "px")]).Should().BeOfType<CssUnitValue>().Which.Value.Should().Be(3);
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-mul", "4.3.1")]
    [SpecFact]
    public void Mul_and_div_fold_numbers_and_keep_one_unit()
    {
        var product = U(2, "px").Mul([U(3, "number")]);
        product.Should().BeOfType<CssUnitValue>().Which.Stringify().Should().Be("6px");

        U(1, "px").Div([U(4, "number")]).Stringify().Should().Be("0.25px");
        U(1, "px").Div([U(2, "em")]).Stringify().Should().Be("calc(1px / 2em)");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-div", "4.3.1")]
    [SpecFact]
    public void Dividing_by_the_number_zero_throws_RangeError()
    {
        var act = () => U(1, "px").Div([U(0, "number")]);

        act.Should().Throw<CssRangeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-add", "4.3.1")]
    [SpecFact]
    public void Adding_incompatible_types_throws_TypeError()
    {
        var act = () => U(1, "px").Add([U(1, "s")]);

        act.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-min", "4.3.1")]
    [SpecFact]
    public void Min_and_max_fold_same_units_and_otherwise_serialize_as_functions()
    {
        U(3, "px").Min([U(1, "px"), U(2, "px")]).Stringify().Should().Be("1px");
        U(3, "px").Max([U(1, "px")]).Stringify().Should().Be("3px");
        U(1, "px").Min([U(2, "em")]).Stringify().Should().Be("min(1px, 2em)");
        new CssMathClamp(U(1, "px"), U(2, "em"), U(3, "px")).Stringify().Should().Be("clamp(1px, 2em, 3px)");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-equals", "4.3.1")]
    [SpecFact]
    public void Equals_compares_structure_and_units()
    {
        var a = new CssMathSum([U(1, "px"), U(2, "em")]);
        var b = new CssMathSum([U(1, "px"), U(2, "em")]);

        a.EqualsAll([b]).Should().BeTrue();
        U(1, "px").EqualsAll([U(1, "px"), U(1, "px")]).Should().BeTrue();
        U(96, "px").EqualsAll([U(1, "in")]).Should().BeFalse();
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-to", "4.3.1")]
    [SpecFact]
    public void To_converts_between_compatible_units_and_through_sums()
    {
        U(1, "in").To("px").Value.Should().Be(96);
        U(1, "turn").To("deg").Value.Should().Be(360);
        U(1000, "ms").To("s").Value.Should().Be(1);
        new CssMathSum([U(1, "px"), U(1, "in")]).To("px").Value.Should().Be(97);
        new CssMathMax([U(1, "in"), U(10, "px")]).To("px").Value.Should().Be(96);
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-to", "4.3.1")]
    [SpecFact]
    public void To_throws_SyntaxError_for_an_unknown_unit_and_TypeError_for_an_incompatible_one()
    {
        var unknown = () => U(1, "px").To("parsecs");
        unknown.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError");

        var incompatible = () => U(1, "px").To("s");
        incompatible.Should().Throw<CssTypeError>();

        var mixed = () => new CssMathSum([U(1, "px"), U(1, "em")]).To("px");
        mixed.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-tosum", "4.3.1")]
    [SpecFact]
    public void ToSum_groups_compatible_units_into_the_requested_units()
    {
        var value = new CssMathSum([U(1, "px"), U(1, "in"), U(2, "em")]);

        var sum = value.ToSum(["px", "em"]);

        sum.Stringify().Should().Be("calc(97px + 2em)");
        value.ToSum([]).Stringify().Should().Be("calc(2em + 97px)");

        var missing = () => value.ToSum(["px"]);
        missing.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#calc-serialization", "6.5")]
    [SpecFact]
    public void Nested_math_values_serialize_with_parentheses_inside_calc()
    {
        var product = new CssMathProduct([new CssMathSum([U(1, "px"), U(2, "em")]), U(3, "number")]);
        product.Stringify().Should().Be("calc((1px + 2em) * 3)");

        new CssMathNegate(U(1, "px")).Stringify().Should().Be("calc(-1px)");
        new CssMathInvert(U(2, "px")).Stringify().Should().Be("calc(1 / 2px)");
        new CssMathMin([new CssMathSum([U(1, "px"), U(2, "em")]), U(3, "px")]).Stringify().Should().Be("min(1px + 2em, 3px)");
    }

    [Spec("css-typed-om-1", Spec + "#unitvalue-serialization", "6.4")]
    [SpecFact]
    public void Non_finite_unit_values_serialize_as_calc_keywords()
    {
        U(double.PositiveInfinity, "px").Stringify().Should().Be("calc(infinity * 1px)");
        U(double.NegativeInfinity, "number").Stringify().Should().Be("calc(-infinity)");
        U(double.NaN, "percent").Stringify().Should().Be("calc(NaN * 1%)");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssunitvalue-cssunitvalue", "4.3.3")]
    [SpecFact]
    public void Unit_names_are_case_insensitive_and_unknown_units_throw()
    {
        U(1, "PX").Unit.Should().Be("px");
        U(1, "khz").Unit.Should().Be("kHz");

        var act = () => U(1, "%");
        act.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssmathsum-cssmathsum", "4.3.4")]
    [SpecFact]
    public void Math_constructors_reject_empty_operands_with_SyntaxError()
    {
        var act = () => new CssMathSum([]);

        act.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-parse", "4.3.1")]
    [SpecFact]
    public void Numeric_parse_builds_the_spec_expression_tree()
    {
        var value = CssNumericValue.Parse("calc(1px - 2 * 3em)");

        var sum = value.Should().BeOfType<CssMathSum>().Subject;
        sum.Values.Length.Should().Be(2);
        sum.Values.Item(0).Should().BeOfType<CssUnitValue>().Which.Unit.Should().Be("px");
        var negate = sum.Values.Item(1).Should().BeOfType<CssMathNegate>().Subject;
        var product = negate.Value.Should().BeOfType<CssMathProduct>().Subject;
        product.Values.Items.Select(v => v.Stringify()).Should().Equal("2", "3em");
        value.Stringify().Should().Be("calc(1px - (2 * 3em))");
    }

    [Spec("css-typed-om-1", Spec + "#reify-a-math-expression", "5")]
    [SpecFact]
    public void A_calc_with_one_value_reifies_as_a_one_term_sum()
    {
        var value = CssNumericValue.Parse("calc(1px)");

        value.Should().BeOfType<CssMathSum>().Which.Values.Length.Should().Be(1);
        CssNumericValue.Parse("calc(1px + 2px + 3px)").Should().BeOfType<CssMathSum>().Which.Values.Length.Should().Be(3);
        CssNumericValue.Parse("min(1px, 2em)").Should().BeOfType<CssMathMin>();
        CssNumericValue.Parse("calc(2 * 3px)").Should().BeOfType<CssMathProduct>().Which.Stringify().Should().Be("calc(2 * 3px)");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-parse", "4.3.1")]
    [SpecFact]
    public void Numeric_parse_rejects_non_numeric_text_with_SyntaxError()
    {
        foreach (var text in new[] { "auto", "1px 2px", "calc(1px + 1s)", "10parsecs" })
        {
            var act = () => CssNumericValue.Parse(text);
            act.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError", text);
        }
    }

    [Spec("css-typed-om-1", Spec + "#numeric-objects", "4.3")]
    [SpecFact]
    public void Math_trees_deeper_than_the_limit_throw_TypeError()
    {
        CssNumericValue value = U(1, "px");
        var act = () =>
        {
            for (int i = 0; i < 1000; i++)
            {
                value = new CssMathNegate(value);
            }
        };

        act.Should().Throw<CssTypeError>();
        value.Stringify().Should().StartWith("calc(");
    }

    [Spec("css-typed-om-1", Spec + "#numeric-objects", "4.3")]
    [SpecFact]
    public void Math_trees_that_reuse_operands_are_limited_by_visited_nodes()
    {
        CssNumericValue value = U(1, "px");
        var act = () =>
        {
            for (int i = 0; i < 40; i++)
            {
                value = new CssMathSum([value, value]);
            }
        };

        act.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#create-a-sum-value", "4.3.1")]
    [SpecFact]
    public void A_product_of_sums_with_too_many_terms_cannot_be_converted()
    {
        var factor = new CssMathSum([U(1, "px"), U(1, "em"), U(1, "vw"), U(1, "vh")]);
        var product = new CssMathProduct([factor, factor, factor, factor, factor, factor]);

        var act = () => product.ToSum([]);

        act.Should().Throw<CssTypeError>();
    }
}
