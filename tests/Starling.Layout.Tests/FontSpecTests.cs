using AwesomeAssertions;
using Starling.Css;
using Starling.Css.Cascade;
using Starling.Css.FontLoading;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Layout.Text;
using Starling.Spec;
using Starling.Css.PropertiesValues;
namespace Starling.Layout.Tests;

[TestClass]
public sealed class FontSpecTests
{
    [TestMethod]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/#font-weight-prop", section: "2.2")]
    public void Computed_font_weight_is_the_requested_weight()
    {
        SpecFromCss("body { font-family: Test; font-weight: 350; }").Selection.Weight.Should().Be(350f);
        SpecFromCss("body { font-family: Test; font-weight: bold; }").Selection.Weight.Should().Be(700f);
        SpecFromCss("body { font-family: Test; }").Selection.Weight.Should().Be(400f);
    }

    [TestMethod]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/#font-stretch-prop", section: "2.3")]
    public void Font_stretch_is_the_requested_width_percentage()
    {
        SpecFromCss("body { font-family: Test; font-stretch: 80%; }").Selection.Width.Should().Be(80f);
        SpecFromCss("body { font-family: Test; font-stretch: condensed; }").Selection.Width.Should().Be(75f);
    }

    [TestMethod]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/#font-style-prop", section: "2.4")]
    public void Font_style_is_the_requested_slope()
    {
        SpecFromCss("body { font-family: Test; font-style: italic; }").Selection.Style.Should().Be(FontStyleRequest.Italic);
        SpecFromCss("body { font-family: Test; font-style: oblique; }").Selection.Style.Should().Be(FontStyleRequest.Oblique(14));
        SpecFromCss("body { font-family: Test; font-style: oblique 20deg; }").Selection.Style.Should().Be(FontStyleRequest.Oblique(20));
        SpecFromCss("body { font-family: Test; }").Selection.Style.Should().Be(FontStyleRequest.Normal);
    }

    [TestMethod]
    public void Explicit_variation_settings_are_kept()
    {
        var spec = SpecFromCss(
            "body { font-family: Test; font-weight: 400; font-variation-settings: 'wght' 600, 'GRAD' 88; }");
        spec.Variations.Should().Contain(v => v.Tag == "wght" && v.Value == 600f);
        spec.Variations.Should().Contain(v => v.Tag == "GRAD" && v.Value == 88f);
    }

    [TestMethod]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/#font-optical-sizing-def", section: "7.9")]
    public void Font_optical_sizing_auto_sets_opsz_to_the_font_size()
    {
        SpecFromCss("body { font-family: Test; font-size: 48px; }")
            .Variations.Should().Contain(new FontVariation("opsz", 48f), "auto is the initial value");
        SpecFromCss("body { font-family: Test; font-size: 12px; }")
            .Variations.Should().Contain(new FontVariation("opsz", 12f));
        SpecFromCss("body { font-family: Test; font-size: 48px; font-optical-sizing: none; }")
            .Variations.Should().NotContain(v => v.Tag == "opsz");
        SpecFromCss("body { font-family: Test; font-size: 48px; font-variation-settings: 'opsz' 20; }")
            .Variations.Should().ContainSingle(v => v.Tag == "opsz").Which.Value.Should().Be(20f, "font-variation-settings wins");
    }

    [TestMethod]
    public void Specs_with_same_variations_are_equal()
    {
        var a = new FontSpec(["Foo"], FontSelection.Default, new[] { new FontVariation("wght", 400) });
        var b = new FontSpec(["Foo"], FontSelection.Default, new[] { new FontVariation("wght", 400) });
        a.Equals(b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [TestMethod]
    public void Specs_with_different_variations_are_distinct()
    {
        var a = new FontSpec(["Foo"], FontSelection.Default, new[] { new FontVariation("wght", 400) });
        var b = new FontSpec(["Foo"], FontSelection.Default, new[] { new FontVariation("wght", 700) });
        a.Equals(b).Should().BeFalse();
    }

    private static FontSpec SpecFromCss(string css)
    {
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css, StyleOrigin.Author));
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var style = engine.Compute(body, context: null);
        return FontSpec.FromStyle(style);
    }
}
