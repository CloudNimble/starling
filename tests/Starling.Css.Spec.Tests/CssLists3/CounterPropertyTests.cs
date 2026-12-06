// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssLists3;

[TestClass]
[Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#counter-properties", section: "4.1")]
public sealed class CounterPropertyTests
{
    private static string Resolved(string declarations, string property)
    {
        var document = new Document();
        var element = document.CreateElement("div");
        document.AppendChild(element);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("div { " + declarations + " }"));
        var style = engine.Compute(element)!;
        return new ComputedStyleDeclaration(name => style.GetResolvedPropertyValue(name, null, null)).GetPropertyValue(property);
    }

    [SpecFact]
    public void Counter_properties_start_as_none()
    {
        Resolved("", "counter-reset").Should().Be("none");
        Resolved("", "counter-increment").Should().Be("none");
        Resolved("", "counter-set").Should().Be("none");
    }

    [SpecFact]
    public void Names_with_optional_integers_parse()
    {
        Resolved("counter-reset: a b 3", "counter-reset").Should().Be("a b 3");
        Resolved("counter-increment: item -2", "counter-increment").Should().Be("item -2");
        Resolved("counter-set: list-item 7", "counter-set").Should().Be("list-item 7");
    }

    [SpecFact]
    public void Invalid_values_are_dropped()
    {
        Resolved("counter-reset: a; counter-reset: 3", "counter-reset").Should().Be("a");
        Resolved("counter-increment: a; counter-increment: a 1.5", "counter-increment").Should().Be("a");
        Resolved("counter-set: a; counter-set: none 2", "counter-set").Should().Be("a");
    }
}
