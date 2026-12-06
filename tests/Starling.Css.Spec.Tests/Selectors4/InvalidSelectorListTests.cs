// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.PropertiesValues;
using Starling.Css.Selectors;
using Starling.Dom;

namespace Starling.Css.Spec.Tests.Selectors4;

/// <summary>
/// <see href="https://drafts.csswg.org/selectors-4/#invalid">Selectors 4 §3.9</see>:
/// one invalid selector makes the whole list invalid, so a style rule with
/// it is dropped and a DOM query with it throws. Only the forgiving lists of
/// <c>:is()</c> and <c>:where()</c> drop single entries.
/// </summary>
[TestClass]
[Spec("selectors-4", "https://drafts.csswg.org/selectors-4/#invalid", section: "3.9")]
public sealed class InvalidSelectorListTests
{
    private static (Element A, Element P) Fixture()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var body = html.AppendChild(doc.CreateElement("body"));
        var a = (Element)body.AppendChild(doc.CreateElement("a"));
        var p = (Element)body.AppendChild(doc.CreateElement("p"));
        return (a, p);
    }

    private static double MarginLeft(StyleEngine engine, Element element) => engine.Compute(element).GetLength(PropertyId.MarginLeft).Value;

    [SpecFact]
    public void An_invalid_selector_drops_the_whole_style_rule()
    {
        var (a, p) = Fixture();
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("""
            a, b:unknown-thing { margin-left: 5px; }
            a, p:: { margin-left: 6px; }
            p, :is(b:unknown-thing, p) { margin-left: 2px; }
            """));

        MarginLeft(engine, a).Should().Be(0);
        MarginLeft(engine, p).Should().Be(2, ":is() forgives its invalid argument");
    }

    [Spec("compat", "https://compat.spec.whatwg.org/#css-simple-pseudo-element-selectors", section: "4")]
    [SpecFact]
    public void An_unknown_webkit_pseudo_element_is_valid_and_matches_nothing()
    {
        var (a, p) = Fixture();
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("""
            a, p::-webkit-unknown-thing { margin-left: 5px; }
            ::-webkit-unknown-thing { margin-left: 9px; }
            p, a::-moz-unknown-thing { margin-left: 7px; }
            """));

        MarginLeft(engine, a).Should().Be(5);
        MarginLeft(engine, p).Should().Be(0);
    }

    [SpecFact]
    public void A_dom_query_with_an_invalid_selector_throws_a_syntax_error()
    {
        var (a, _) = Fixture();

        var query = () => a.OwnerDocument!.QuerySelector("a, b:unknown-thing");
        query.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError");
        a.Matches("a, p::-webkit-unknown-thing").Should().BeTrue();
    }

    [Spec("css-namespaces-3", "https://drafts.csswg.org/css-namespaces/#prefixes", section: "3")]
    [SpecFact]
    public void Cssom_selector_text_resolves_prefixes_against_the_sheet()
    {
        var sheet = new CssomStyleSheet(CssParser.ParseStyleSheet("""
            @namespace svg url(http://www.w3.org/2000/svg);
            svg|a { color: red; }
            """));
        var rule = (CssomStyleRule)sheet.CssRules.Item(1)!;
        rule.SelectorText.Should().Be("svg|a");

        rule.SelectorText = "svg|circle";
        rule.SelectorText.Should().Be("svg|circle");
        rule.SelectorText = "html|p";
        rule.SelectorText.Should().Be("svg|circle", "an undeclared prefix makes the selector invalid");

        sheet.InsertRule("svg|rect { color: blue; }", 2).Should().Be(2);
        var insertUndeclared = () => sheet.InsertRule("html|p { color: blue; }", 3);
        insertUndeclared.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError");
    }
}
