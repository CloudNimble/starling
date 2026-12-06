// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cssom;
using Starling.Css.Parser;

namespace Starling.Css.Spec.Tests.CssCssom1;

/// <summary>A rule's declaration block holds only the declarations that are
/// valid in its context: properties in a style rule, the rule's own
/// descriptors in <c>@font-face</c> and <c>@page</c>.</summary>
[TestClass]
public sealed class DeclarationBlockValidityTests
{
    [Spec("cssom", "https://drafts.csswg.org/cssom/#parse-a-css-declaration-block", section: "6.6")]
    [SpecFact]
    public void A_style_rule_drops_invalid_and_unknown_declarations_at_parse_time()
    {
        var style = Rule<CssomStyleRule>("p { color: red; color: 10px; widht: 5px; width: 10px; -webkit-color: blue }").Style;

        style.CssText.Should().Be("color: red; width: 10px;");
        style.Count.Should().Be(2);
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstyledeclaration-setproperty", section: "6.6.1")]
    [SpecFact]
    public void SetProperty_with_an_invalid_value_leaves_a_style_rule_unchanged()
    {
        var style = Rule<CssomStyleRule>("p { color: red }").Style;

        style.SetProperty("color", "10px", string.Empty);
        style.SetProperty("widht", "5px", string.Empty);

        style.CssText.Should().Be("color: red;");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstyledeclaration-csstext", section: "6.6.1")]
    [SpecFact]
    public void Setting_cssText_keeps_only_valid_declarations()
    {
        var style = Rule<CssomStyleRule>("p { color: red }").Style;

        style.CssText = "color: 10px; margin-left: 5px; foo: bar";

        style.CssText.Should().Be("margin-left: 5px;");
    }

    [Spec("css-fonts-4", "https://www.w3.org/TR/css-fonts-4/#font-face-rule", section: "4")]
    [SpecFact]
    public void A_font_face_rule_keeps_only_valid_descriptors()
    {
        var style = Rule<CssomFontFaceRule>(
            "@font-face { font-family: A; font-weight: banana; color: red; font-display: swap; font-display: sometimes }").Style;

        style.Count.Should().Be(2);
        style.GetPropertyValue("font-family").Should().Be("A");
        style.GetPropertyValue("font-display").Should().Be("swap");
        style.GetPropertyValue("font-weight").Should().BeEmpty();
        style.GetPropertyValue("color").Should().BeEmpty();
    }

    [Spec("css-fonts-4", "https://www.w3.org/TR/css-fonts-4/#font-face-rule", section: "4")]
    [SpecFact]
    [DataRow("src", "url(a.woff2) format(\"woff2\"), local(Arial)")]
    [DataRow("src", "url(a.woff2) format(woff2) tech(variations)")]
    [DataRow("unicode-range", "U+0-7F, U+400-4FF, U+4??")]
    [DataRow("font-weight", "100 900")]
    [DataRow("font-style", "oblique 10deg 20deg")]
    [DataRow("font-stretch", "75% 125%")]
    [DataRow("font-family", "Open Sans")]
    [DataRow("font-feature-settings", "\"liga\" 0")]
    [DataRow("ascent-override", "90%")]
    [DataRow("size-adjust", "110%")]
    public void A_font_face_rule_keeps_a_valid_descriptor(string name, string value)
        => Rule<CssomFontFaceRule>($"@font-face {{ {name}: {value} }}").Style.GetPropertyValue(name).Should().NotBeEmpty();

    [Spec("css-fonts-4", "https://www.w3.org/TR/css-fonts-4/#font-face-rule", section: "4")]
    [SpecFact]
    public void SetProperty_on_a_font_face_rule_checks_the_descriptor_grammar()
    {
        var style = Rule<CssomFontFaceRule>("@font-face { font-family: A; font-display: swap }").Style;

        style.SetProperty("font-display", "sometimes", string.Empty);
        style.SetProperty("color", "red", string.Empty);
        style.SetProperty("font-weight", "300 500", string.Empty);

        style.GetPropertyValue("font-display").Should().Be("swap");
        style.GetPropertyValue("color").Should().BeEmpty();
        style.GetPropertyValue("font-weight").Should().Be("300 500");
    }

    [Spec("css-page-3", "https://www.w3.org/TR/css-page-3/#page-properties", section: "3.6")]
    [SpecFact]
    public void A_page_rule_keeps_page_descriptors_and_valid_properties()
    {
        var style = Rule<CssomPageRule>("@page { size: banana; page-orientation: rotate-left; margin-top: 1in; margin-top: red; foo: 1 }").Style;

        style.Count.Should().Be(2);
        style.GetPropertyValue("page-orientation").Should().Be("rotate-left");
        style.GetPropertyValue("margin-top").Should().Be("1in");
        style.GetPropertyValue("size").Should().BeEmpty();
    }

    private static T Rule<T>(string css)
        where T : CssomRule
        => new CssomStyleSheet(CssParser.ParseStyleSheet(css)).CssRules.Rules.OfType<T>().First();
}
