// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cssom;
using Starling.Css.TypedOm;

namespace Starling.Css.Spec.Tests.CssTypedOm1;

[TestClass]
public sealed class CssTypedOmValueTests
{
    private const string Spec = "https://drafts.css-houdini.org/css-typed-om-1/";

    private static CssUnitValue U(double value, string unit) => new(value, unit);

    private static StylePropertyMap NewRuleMap(out CssomStyleRule rule)
    {
        rule = new CssomStyleRule("div", new CssomDeclarationBlock());
        return rule.StyleMap;
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssstylevalue-parse", "2")]
    [SpecFact]
    public void Parse_throws_TypeError_for_an_unknown_property_or_an_invalid_value()
    {
        var unknown = () => CssStyleValue.Parse("not-a-property", "1px");
        unknown.Should().Throw<CssTypeError>();

        var invalid = () => CssStyleValue.Parse("width", "1px; color: red");
        invalid.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssstylevalue-parseall", "2")]
    [SpecFact]
    public void ParseAll_returns_one_value_per_iteration_of_a_list_valued_property()
    {
        var values = CssStyleValue.ParseAll("transition-duration", "1s, 2s, 3s");

        values.Select(v => v.Stringify()).Should().Equal("1s", "2s", "3s");
        CssStyleValue.Parse("transition-duration", "1s, 2s").Stringify().Should().Be("1s");
    }

    [Spec("css-typed-om-1", Spec + "#reify-a-list-of-component-values", "5.3")]
    [SpecFact]
    public void A_value_with_var_reifies_as_strings_and_variable_references()
    {
        var value = CssStyleValue.Parse("width", "calc(42px + var(--foo, 15em) + var(--bar))");

        var unparsed = value.Should().BeOfType<CssUnparsedValue>().Subject;
        unparsed.Length.Should().Be(5);
        unparsed.Item(0).Should().Be(new CssUnparsedSegment.Text("calc(42px + "));
        var foo = unparsed.Item(1).Should().BeOfType<CssUnparsedSegment.Variable>().Subject.Reference;
        foo.Variable.Should().Be("--foo");
        foo.Fallback!.Item(0).Should().Be(new CssUnparsedSegment.Text(" 15em"));
        unparsed.Item(2).Should().Be(new CssUnparsedSegment.Text(" + "));
        unparsed.Item(3).Should().BeOfType<CssUnparsedSegment.Variable>().Which.Reference.Fallback.Should().BeNull();
        unparsed.Item(4).Should().Be(new CssUnparsedSegment.Text(")"));
        unparsed.Stringify().Should().Be("calc(42px + var(--foo, 15em) + var(--bar))");
    }

    [Spec("css-typed-om-1", Spec + "#reify-stylevalue", "5")]
    [SpecFact]
    public void Custom_properties_reify_as_unparsed_values()
    {
        var value = CssStyleValue.Parse("--x", " 10px ");

        value.Should().BeOfType<CssUnparsedValue>().Which.Stringify().Should().Be("10px");
    }

    [Spec("css-typed-om-1", Spec + "#reify-ident", "5.3")]
    [SpecFact]
    public void A_color_keyword_reifies_as_a_direct_value_but_currentcolor_is_a_keyword()
    {
        var red = CssStyleValue.Parse("color", "red");
        red.Should().NotBeOfType<CssKeywordValue>();
        red.Stringify().Should().Be("red");

        CssStyleValue.Parse("color", "currentcolor").Should().BeOfType<CssKeywordValue>();
        CssStyleValue.Parse("display", "block").Should().BeOfType<CssKeywordValue>().Which.Value.Should().Be("block");
    }

    [Spec("css-typed-om-1", Spec + "#imagevalue-objects", "4.5")]
    [SpecFact]
    public void An_image_reifies_as_an_opaque_image_value()
    {
        CssStyleValue.Parse("background-image", "url(\"a.png\")").Should().BeOfType<CssImageValue>()
            .Which.Stringify().Should().Be("url(\"a.png\")");
    }

    [Spec("css-typed-om-1", Spec + "#reify-transformvalue", "5.3")]
    [SpecFact]
    public void A_transform_list_reifies_into_components_and_a_matrix()
    {
        var value = CssStyleValue.Parse("transform", "translate(10px, 20px) rotate(90deg)");

        var transform = value.Should().BeOfType<CssTransformValue>().Subject;
        transform.Length.Should().Be(2);
        transform.Item(0).Should().BeOfType<CssTranslate>();
        transform.Item(1).Should().BeOfType<CssRotate>();
        transform.Is2D.Should().BeTrue();
        transform.Stringify().Should().Be("translate(10px, 20px) rotate(90deg)");

        var m = transform.ToMatrix().ToFloat64Array();
        m[12].Should().Be(10);
        m[13].Should().Be(20);
        m[0].Should().BeApproximately(0, 1e-12);
        m[1].Should().BeApproximately(1, 1e-12);
    }

    [Spec("css-typed-om-1", Spec + "#transformvalue-serialization", "6.6")]
    [SpecFact]
    public void Transform_components_serialize_per_their_2D_flag()
    {
        new CssTranslate(U(1, "px"), U(2, "px"), U(3, "px")).Stringify().Should().Be("translate3d(1px, 2px, 3px)");
        new CssScale(U(2, "number"), U(2, "number"), null).Stringify().Should().Be("scale(2)");
        new CssScale(U(2, "number"), U(3, "number"), null).Stringify().Should().Be("scale(2, 3)");
        new CssRotate(U(1, "number"), U(0, "number"), U(0, "number"), U(45, "deg")).Stringify().Should().Be("rotate3d(1, 0, 0, 45deg)");
        new CssSkew(U(10, "deg"), U(0, "deg")).Stringify().Should().Be("skew(10deg)");
        new CssPerspective(new CssPerspectiveLength.Length(U(-1, "px"))).Stringify().Should().Be("perspective(calc(-1px))");
        new CssPerspective(new CssPerspectiveLength.Keyword(new CssKeywordValue("none"))).Stringify().Should().Be("perspective(none)");
    }

    [Spec("css-typed-om-1", Spec + "#transformvalue-objects", "4.4")]
    [SpecFact]
    public void Transform_components_reject_values_of_the_wrong_type()
    {
        var translate = () => new CssTranslate(U(1, "deg"), U(0, "px"), null);
        translate.Should().Throw<CssTypeError>();

        var rotate = () => new CssRotate(U(1, "px"));
        rotate.Should().Throw<CssTypeError>();

        var perspective = () => new CssPerspective(new CssPerspectiveLength.Keyword(new CssKeywordValue("auto")));
        perspective.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-csstransformcomponent-tomatrix", "4.4")]
    [SpecFact]
    public void A_relative_length_cannot_become_a_matrix()
    {
        var act = () => new CssTranslate(U(1, "em"), U(0, "px"), null).ToMatrix();

        act.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-csskeywordvalue-csskeywordvalue", "4.2")]
    [SpecFact]
    public void Keywords_and_variable_names_are_validated()
    {
        var keyword = () => new CssKeywordValue(string.Empty);
        keyword.Should().Throw<CssTypeError>();

        var variable = () => new CssVariableReferenceValue("foo", null);
        variable.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#unparsedvalue-serialization", "6.1")]
    [SpecFact]
    public void An_unparsed_value_that_contains_itself_throws_RangeError_when_serialized()
    {
        var value = new CssUnparsedValue([new CssUnparsedSegment.Text("a")]);
        value.SetItem(new CssUnparsedSegment.Variable(new CssVariableReferenceValue("--x", value)), 1);

        var act = () => value.Stringify();

        act.Should().Throw<CssRangeError>();
    }

    [Spec("css-typed-om-1", Spec + "#unparsedvalue-serialization", "6.1")]
    [SpecFact]
    public void An_unparsed_value_whose_shared_fallbacks_repeat_too_much_text_throws_RangeError()
    {
        var value = new CssUnparsedValue([new CssUnparsedSegment.Text(new string('a', 1 << 20))]);
        for (int i = 0; i < 20; i++)
        {
            var reference = new CssUnparsedSegment.Variable(new CssVariableReferenceValue("--x", value));
            value = new CssUnparsedValue([reference, reference]);
        }

        var act = () => value.Stringify();

        act.Should().Throw<CssRangeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssstylevalue-parse", "2")]
    [SpecFact]
    public void A_long_run_of_sign_operators_is_parsed_without_exhausting_the_stack()
    {
        string text = "calc(" + string.Concat(Enumerable.Repeat("- ", 200_000)) + "1px)";

        var value = CssStyleValue.Parse("width", text);

        value.Should().NotBeAssignableTo<CssNumericValue>();
    }

    [Spec("css-typed-om-1", Spec + "#unparsedvalue-objects", "4.1")]
    [SpecFact]
    public void An_indexed_write_past_the_end_throws_RangeError()
    {
        var value = new CssUnparsedValue([new CssUnparsedSegment.Text("a")]);

        var act = () => value.SetItem(new CssUnparsedSegment.Text("b"), 5);

        act.Should().Throw<CssRangeError>();
        value.Length.Should().Be(1);
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssstylevalue-parse", "2")]
    [SpecFact]
    public void Deeply_nested_text_throws_TypeError_without_exhausting_the_stack()
    {
        string text = new string('(', 100_000) + "1px" + new string(')', 100_000);

        var act = () => CssStyleValue.Parse("width", "calc" + text);

        act.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-stylepropertymap-set", "3")]
    [SpecFact]
    public void Set_writes_the_declaration_and_get_reifies_it()
    {
        var map = NewRuleMap(out var rule);

        map.Set("width", [new StylePropertyInput.Value(U(10, "px"))]);
        map.Set("transition-duration", [new StylePropertyInput.Value(U(1, "s")), new StylePropertyInput.Text("2s")]);

        rule.Style.GetPropertyValue("width").Should().Be("10px");
        map.Get("width").Should().BeOfType<CssUnitValue>().Which.Value.Should().Be(10);
        map.GetAll("transition-duration").Select(v => v.Stringify()).Should().Equal("1s", "2s");
        map.Has("WIDTH").Should().BeTrue();
    }

    [Spec("css-typed-om-1", Spec + "#dom-stylepropertymap-set", "3")]
    [SpecFact]
    public void Set_rejects_values_that_do_not_match_the_property()
    {
        var map = NewRuleMap(out var rule);

        var keyword = () => map.Set("overscroll-behavior-x", [new StylePropertyInput.Value(new CssKeywordValue("bogus"))]);
        keyword.Should().Throw<CssTypeError>();

        var length = () => map.Set("overscroll-behavior-x", [new StylePropertyInput.Value(U(1, "px"))]);
        length.Should().Throw<CssTypeError>();

        var several = () => map.Set("width", [new StylePropertyInput.Text("1px"), new StylePropertyInput.Text("2px")]);
        several.Should().Throw<CssTypeError>();

        var unknown = () => map.Set("no-such-property", [new StylePropertyInput.Text("1px")]);
        unknown.Should().Throw<CssTypeError>();

        var injected = () => map.Set("width", [new StylePropertyInput.Text("1px; color: red")]);
        injected.Should().Throw<CssTypeError>();

        rule.Style.CssText.Should().BeEmpty();
    }

    [Spec("css-typed-om-1", Spec + "#dom-stylepropertymap-set", "3")]
    [SpecFact]
    public void A_direct_value_can_only_be_set_on_its_own_property()
    {
        var map = NewRuleMap(out _);
        var red = CssStyleValue.Parse("color", "red");

        map.Set("color", [new StylePropertyInput.Value(red)]);
        var act = () => map.Set("background-color", [new StylePropertyInput.Value(red)]);

        act.Should().Throw<CssTypeError>();
        map.Get("color")!.Stringify().Should().Be("red");
    }

    [Spec("css-typed-om-1", Spec + "#dom-stylepropertymap-append", "3")]
    [SpecFact]
    public void Append_adds_iterations_to_list_valued_properties_only()
    {
        var map = NewRuleMap(out _);

        map.Append("transition-duration", [new StylePropertyInput.Text("1s")]);
        map.Append("transition-duration", [new StylePropertyInput.Value(U(2, "s"))]);
        var single = () => map.Append("width", [new StylePropertyInput.Text("1px")]);

        map.GetAll("transition-duration").Select(v => v.Stringify()).Should().Equal("1s", "2s");
        single.Should().Throw<CssTypeError>();
    }

    [Spec("css-typed-om-1", Spec + "#dom-stylepropertymap-delete", "3")]
    [SpecFact]
    public void Delete_and_clear_remove_declarations()
    {
        var map = NewRuleMap(out var rule);
        map.Set("width", [new StylePropertyInput.Text("1px")]);
        map.Set("height", [new StylePropertyInput.Text("2px")]);

        map.Delete("width");
        map.Size.Should().Be(1);
        map.Clear();

        map.Size.Should().Be(0);
        rule.Style.CssText.Should().BeEmpty();
    }

    [Spec("css-typed-om-1", Spec + "#the-stylepropertymap", "3")]
    [SpecFact]
    public void Entries_list_standard_then_prefixed_then_custom_properties_in_code_point_order()
    {
        var map = NewRuleMap(out _);
        map.Set("--b", [new StylePropertyInput.Text("1")]);
        map.Set("width", [new StylePropertyInput.Text("1px")]);
        map.Set("color", [new StylePropertyInput.Text("red")]);
        map.Set("--a", [new StylePropertyInput.Text("2")]);

        map.Entries().Select(e => e.Property).Should().Equal("color", "width", "--a", "--b");
    }

    [Spec("css-typed-om-1", Spec + "#declared-stylepropertymap-objects", "3.2")]
    [SpecFact]
    public void A_rule_returns_the_same_map_every_time()
    {
        var rule = new CssomStyleRule("p", new CssomDeclarationBlock());

        rule.StyleMap.Should().BeSameAs(rule.StyleMap);
    }
}
