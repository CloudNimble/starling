using AwesomeAssertions;
using Starling.Css;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Layout.Text;
using Starling.Spec;
namespace Starling.Layout.Tests;

[TestClass]
public sealed class FontSpecTests
{
    [TestMethod]
    public void Numeric_font_weight_drives_wght_variation()
    {
        var spec = SpecFromCss("body { font-family: Test; font-weight: 350; }");
        spec.Variations.Should().Contain(v => v.Tag == "wght" && v.Value == 350f);
    }

    [TestMethod]
    public void Font_stretch_percentage_drives_wdth_variation()
    {
        var spec = SpecFromCss("body { font-family: Test; font-stretch: 80%; }");
        spec.Variations.Should().Contain(v => v.Tag == "wdth" && v.Value == 80f);
    }

    [TestMethod]
    public void Font_stretch_keyword_maps_to_wdth()
    {
        var spec = SpecFromCss("body { font-family: Test; font-stretch: condensed; }");
        spec.Variations.Should().Contain(v => v.Tag == "wdth" && v.Value == 75f);
    }

    [TestMethod]
    public void Explicit_variation_settings_override_derived_axes()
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
        var a = new FontSpec(["Foo"], false, false, new[] { new FontVariation("wght", 400) });
        var b = new FontSpec(["Foo"], false, false, new[] { new FontVariation("wght", 400) });
        a.Equals(b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [TestMethod]
    public void Specs_with_different_variations_are_distinct()
    {
        var a = new FontSpec(["Foo"], false, false, new[] { new FontVariation("wght", 400) });
        var b = new FontSpec(["Foo"], false, false, new[] { new FontVariation("wght", 700) });
        a.Equals(b).Should().BeFalse();
    }

    private static FontSpec SpecFromCss(string css)
    {
        var engine = new StyleEngine();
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
