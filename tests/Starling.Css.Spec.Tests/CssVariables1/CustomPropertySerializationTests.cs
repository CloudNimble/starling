// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Css.PropertiesValues;
using Starling.Dom;

namespace Starling.Css.Spec.Tests.CssVariables1;

/// <summary>Custom property values serialize as the author wrote them (CSS
/// Variables 1 §4.1); strings and url() keep their contents (CSSOM §6.7.2).</summary>
[TestClass]
public sealed class CustomPropertySerializationTests
{
    private const string Css =
        "div { --a:   1px   2px /* c */  3px; --s: \"a  b\"; --e:; --i: x  y !important; --n: 1.0E1 \\41 ; "
        + "content: \"a  b\"; background-image: url(\"a b.png\"); }";

    private static ComputedStyle Compute(string css)
    {
        var doc = new Document();
        var el = doc.CreateElement("div");
        doc.AppendChild(el);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return engine.Compute(el);
    }

    [Spec("css-variables-1", "https://drafts.csswg.org/css-variables-1/#serializing-custom-props", section: "4.1")]
    [SpecFact]
    [DataRow("--a", "1px   2px /* c */  3px")]
    [DataRow("--s", "\"a  b\"")]
    [DataRow("--e", " ")]
    [DataRow("--i", "x  y")]
    [DataRow("--n", "1.0E1 \\41")]
    public void Computed_custom_property_serializes_as_written(string name, string expected)
        => Compute(Css).GetPropertyValue(name).Should().Be(expected);

    [Spec("css-variables-1", "https://drafts.csswg.org/css-variables-1/#serializing-custom-props", section: "4.1")]
    [SpecFact]
    [DataRow("--a: 1px /* c */ 2px; --b: var(--a)", "1px /* c */ 2px")]
    [DataRow("--b: a /* x */ var(--missing, 1 /* y */  2) c", "a /* x */ 1 /* y */  2 c")]
    [DataRow("--a: foo; --b: var(--a)bar", "foo/**/bar")]
    [DataRow("--a: 1; --b: var(--a)px", "1/**/px")]
    [DataRow("--a: -; --b: var(--a)var(--a)", "-/**/-")]
    [DataRow("--a: 2 /* two */; --b: calc(var(--a) * 3) /* six */", "calc(2 /* two */ * 3) /* six */")]
    public void Substituted_custom_property_keeps_comments_and_separates_merging_tokens(string declarations, string expected)
        => Compute($"div {{ {declarations} }}").GetPropertyValue("--b").Should().Be(expected);

    [Spec("css-variables-1", "https://drafts.csswg.org/css-variables-1/#serializing-custom-props", section: "4.1")]
    [SpecFact]
    [DataRow("--a", "1px   2px /* c */  3px")]
    [DataRow("--s", "\"a  b\"")]
    [DataRow("content", "\"a  b\"")]
    [DataRow("background-image", "url(\"a b.png\")")]
    public void Rule_declaration_serializes_strings_and_custom_values_unaltered(string name, string expected)
    {
        var rule = (StyleRule)CssParser.ParseStyleSheet(Css).Rules.Single();
        var block = new CssomDeclarationBlock(rule.Declarations);

        block.GetPropertyValue(name).Should().Be(expected);
    }

    [Spec("css-variables-1", "https://drafts.csswg.org/css-variables-1/#serializing-custom-props", section: "4.1")]
    [SpecFact]
    public void SetProperty_on_a_custom_property_round_trips()
    {
        var block = new CssomDeclarationBlock();
        block.SetProperty("--x", "  a   b  /* z */ c ", null);

        block.GetPropertyValue("--x").Should().Be("a   b  /* z */ c");
    }

    [Spec("css-properties-values-api-1", "https://drafts.css-houdini.org/css-properties-values-api-1/#the-csspropertyrule-interface", section: "4.1")]
    [SpecFact]
    public void Property_rule_initial_value_keeps_its_white_space()
    {
        var rule = (AtRule)CssParser.ParseStyleSheet(
            "@property --p { syntax: \"<length>+\"; inherits: false; initial-value: 1px   2px; }").Rules.Single();

        PropertyDefinitionParser.TryParse(rule, out var registered).Should().BeTrue();
        registered!.InitialValue.Should().Be("1px   2px");
    }
}
