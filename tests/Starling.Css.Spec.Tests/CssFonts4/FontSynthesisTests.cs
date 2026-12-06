// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Values;

namespace Starling.Css.Spec.Tests.CssFonts4;

[TestClass]
[Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-synthesis")]
public sealed class FontSynthesisTests
{
    private static Dictionary<PropertyId, CssValue> Expand(string css)
    {
        var sheet = CssParser.ParseStyleSheet($"x {{ {css} }}");
        var rule = (StyleRule)sheet.Rules[0];
        return rule.Declarations.SelectMany(PropertyRegistry.Parse).ToDictionary(d => d.Id, d => d.Value);
    }

    [SpecFact]
    public void Shorthand_sets_each_listed_synthesis_to_auto_and_the_rest_to_none()
    {
        Expand("font-synthesis: style small-caps;").Should().BeEquivalentTo(new Dictionary<PropertyId, CssValue>
        {
            [PropertyId.FontSynthesisWeight] = new CssKeyword("none"),
            [PropertyId.FontSynthesisStyle] = new CssKeyword("auto"),
        });
        Expand("font-synthesis: none;")[PropertyId.FontSynthesisWeight].Should().Be(new CssKeyword("none"));
        Expand("font-synthesis: weight style;")[PropertyId.FontSynthesisStyle].Should().Be(new CssKeyword("auto"));
    }

    [SpecFact]
    public void Shorthand_rejects_repeated_or_unknown_keywords()
    {
        Expand("font-synthesis: weight weight;").Should().BeEmpty();
        Expand("font-synthesis: none weight;").Should().BeEmpty();
        Expand("font-synthesis: bold;").Should().BeEmpty();
    }

    [SpecFact]
    public void Longhands_take_auto_or_none()
    {
        Expand("font-synthesis-weight: none;")[PropertyId.FontSynthesisWeight].Should().Be(new CssKeyword("none"));
        Expand("font-synthesis-style: italic;").Should().BeEmpty();
    }
}
