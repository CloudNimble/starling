// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssColor4;

/// <summary>Computed and specified color serialization (CSS Color 4 §15,
/// CSS Color 5 §2.4, CSSOM "serialize a CSS component value").</summary>
[TestClass]
public sealed class ColorSerializationTests
{
    private static string Computed(string color)
    {
        var doc = new Document();
        var el = doc.CreateElement("div");
        doc.AppendChild(el);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet($"div {{ color: {color} }}"));
        return ComputedStyle.ToCssText(engine.Compute(el).Get(PropertyId.Color));
    }

    [Spec("css-color-4", "https://drafts.csswg.org/css-color-4/#serializing-alpha-values", section: "15.2")]
    [SpecFact]
    [DataRow("rgb(255 0 0 / 50%)", "rgba(255, 0, 0, 0.5)")]
    [DataRow("rgba(1, 2, 3, 0.502)", "rgba(1, 2, 3, 0.5)")]
    [DataRow("#ff000080", "rgba(255, 0, 0, 0.5)")]
    [DataRow("rgb(0 0 0 / 0.2)", "rgba(0, 0, 0, 0.2)")]
    [DataRow("rgb(0 0 0 / 0.123)", "rgba(0, 0, 0, 0.12)")]
    [DataRow("hsl(120 100% 50% / .25)", "rgba(0, 255, 0, 0.25)")]
    [DataRow("hwb(0 0% 0%)", "rgb(255, 0, 0)")]
    [DataRow("red", "rgb(255, 0, 0)")]
    [DataRow("transparent", "rgba(0, 0, 0, 0)")]
    public void Legacy_colors_compute_to_rgb_with_the_shortest_round_tripping_alpha(string color, string expected)
        => Computed(color).Should().Be(expected);

    [Spec("css-color-4", "https://drafts.csswg.org/css-color-4/#serializing-lab-lch", section: "15.3")]
    [SpecFact]
    [DataRow("oklch(0.5 0.1 120 / 0.5)", "oklch(0.5 0.1 120 / 0.5)")]
    [DataRow("oklab(40% 0.1 -0.1)", "oklab(0.4 0.1 -0.1)")]
    [DataRow("lab(50 20 -30)", "lab(50 20 -30)")]
    [DataRow("lch(50 30 none)", "lch(50 30 none)")]
    [DataRow("color(display-p3 1 0 0)", "color(display-p3 1 0 0)")]
    [DataRow("color(srgb 0.25 0.5 1 / 0.75)", "color(srgb 0.25 0.5 1 / 0.75)")]
    public void Modern_colors_compute_to_their_own_function(string color, string expected)
        => Computed(color).Should().Be(expected);

    [Spec("css-color-5", "https://drafts.csswg.org/css-color-5/#serial-color-mix", section: "2.4")]
    [SpecFact]
    [DataRow("color-mix(in srgb, red, blue)", "color(srgb 0.5 0 0.5)")]
    [DataRow("color-mix(in oklab, white, black)", "oklab(0.5 0 0)")]
    [DataRow("color-mix(in hsl, red, blue)", "rgb(255, 0, 255)")]
    public void Color_mix_computes_to_a_color_in_its_interpolation_space(string color, string expected)
        => Computed(color).Should().Be(expected);

    [Spec("cssom", "https://drafts.csswg.org/cssom/#serializing-css-values", section: "6.7.2")]
    [SpecFact]
    [DataRow("rgb(255 0 0 / 50%)", "rgba(255, 0, 0, 0.5)")]
    [DataRow("#FF000080", "rgba(255, 0, 0, 0.5)")]
    [DataRow("hsl(120deg 100% 50%)", "rgb(0, 255, 0)")]
    [DataRow("red", "red")]
    [DataRow("currentcolor", "currentcolor")]
    [DataRow("oklch(50% 0.1 120deg)", "oklch(0.5 0.1 120)")]
    [DataRow("color(display-p3 1 0 0)", "color(display-p3 1 0 0)")]
    [DataRow("color-mix(in srgb, red, blue)", "color-mix(in srgb, red, blue)")]
    public void Specified_colors_serialize_in_their_canonical_form(string color, string expected)
    {
        var block = new CssomDeclarationBlock();
        block.SetProperty("color", color, null);

        block.GetPropertyValue("color").Should().Be(expected);
    }
}
