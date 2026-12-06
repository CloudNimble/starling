// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.PropertiesValues;
using Starling.Dom;

namespace Starling.Css.Spec.Tests.CssNamespaces3;

/// <summary>
/// <see href="https://www.w3.org/TR/css-namespaces-3/">CSS Namespaces 3</see>:
/// <c>@namespace</c> prefixes and the default namespace in the selectors of
/// a sheet, through <c>StyleEngine.Compute</c>.
/// </summary>
[TestClass]
[Spec("css-namespaces-3", "https://www.w3.org/TR/css-namespaces-3/")]
public sealed class NamespaceSelectorTests
{
    private const string SvgNamespace = "http://www.w3.org/2000/svg";

    private static (Element HtmlA, Element SvgA) Build()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var htmlA = doc.CreateElement("a");
        html.AppendChild(htmlA);
        var svg = doc.CreateElementNS(SvgNamespace, "svg");
        html.AppendChild(svg);
        var svgA = doc.CreateElementNS(SvgNamespace, "a");
        svg.AppendChild(svgA);
        return (htmlA, svgA);
    }

    private static double MarginLeft(string css, Element element)
    {
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return engine.Compute(element).GetLength(PropertyId.MarginLeft).Value;
    }

    [Spec("css-namespaces-3", "https://www.w3.org/TR/css-namespaces-3/#css-qnames", section: "5")]
    [SpecFact]
    [DataRow("@namespace svg url(http://www.w3.org/2000/svg); svg|a { margin-left: 5px }", 0, 5)]
    [DataRow("@namespace s \"http://www.w3.org/2000/svg\"; s|* { margin-left: 5px }", 0, 5)]
    [DataRow("*|a { margin-left: 5px }", 5, 5)]
    [DataRow("|a { margin-left: 5px }", 0, 0)]
    [DataRow("@namespace url(http://www.w3.org/1999/xhtml); a { margin-left: 5px }", 5, 0)]
    [DataRow("@namespace url(http://www.w3.org/1999/xhtml); *|a { margin-left: 5px }", 5, 5)]
    [DataRow("foo|a { margin-left: 5px } a { margin-left: 2px }", 2, 2)]
    public void A_prefix_selects_the_namespace_its_sheet_declares(string css, double html, double svg)
    {
        var (htmlA, svgA) = Build();

        MarginLeft(css, htmlA).Should().Be(html);
        MarginLeft(css, svgA).Should().Be(svg);
    }

    [Spec("css-nesting-1", "https://www.w3.org/TR/css-nesting-1/#nest-selector", section: "3")]
    [SpecFact]
    public void A_nested_rule_keeps_namespaces_and_attribute_flags()
    {
        var (htmlA, svgA) = Build();
        htmlA.SetAttribute("data-x", "ABC");
        var css = "@namespace svg url(http://www.w3.org/2000/svg); html { svg|a { margin-left: 5px } [data-x=abc i] { margin-left: 7px } }";

        MarginLeft(css, svgA).Should().Be(5);
        MarginLeft(css, htmlA).Should().Be(7);
    }
}
