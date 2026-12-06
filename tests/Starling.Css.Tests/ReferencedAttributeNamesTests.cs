// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Tests;

[TestClass]
public sealed class ReferencedAttributeNamesTests
{
    [TestMethod]
    [DataRow("[data-a]{color:red}", "data-a")]
    [DataRow("[data-a=x]{color:red}", "data-a")]
    [DataRow("[data-a^=x]{color:red}", "data-a")]
    [DataRow("[data-a$=x]{color:red}", "data-a")]
    [DataRow("[data-a*=x]{color:red}", "data-a")]
    [DataRow("[data-a~=x]{color:red}", "data-a")]
    [DataRow("[data-a|=x]{color:red}", "data-a")]
    [DataRow("p:not([data-a]){color:red}", "data-a")]
    [DataRow("p:is(.x, [data-a]) span{color:red}", "data-a")]
    [DataRow("div:has(> [data-a]){color:red}", "data-a")]
    [DataRow("li:nth-child(2 of [data-a]){color:red}", "data-a")]
    [DataRow("@media (min-width: 99999px){[data-a]{color:red}}", "data-a")]
    [DataRow("@supports (display: grid){[data-a]{color:red}}", "data-a")]
    [DataRow("@layer base{[data-a]{color:red}}", "data-a")]
    [DataRow(".card{&[data-a]{color:red}}", "data-a")]
    [DataRow("p::after{content:attr(data-a)}", "data-a")]
    [DataRow("p::after{content:\"(\" attr(data-a) \")\"}", "data-a")]
    [DataRow("p::after{content:ATTR(data-a)}", "data-a")]
    [DataRow("p{width:attr(data-a px, 10px)}", "data-a")]
    [DataRow("p{width:calc(attr(data-a px) + 1px)}", "data-a")]
    [DataRow("p{--label:attr(data-a)}", "data-a")]
    [DataRow("p{margin:var(--gap, attr(data-a px))}", "data-a")]
    [DataRow("p::after{content:attr(data-b, attr(data-a))}", "data-a")]
    [DataRow("@media (min-width: 99999px){p::after{content:attr(data-a)}}", "data-a")]
    [DataRow(".card{& p::after{content:attr(data-a)}}", "data-a")]
    public void Stylesheet_that_reads_an_attribute_names_it(string css, string expected)
    {
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);

        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));

        engine.ReferencedAttributeNames.Should().Contain(expected);
    }

    [TestMethod]
    public void Stylesheet_names_only_the_attributes_it_reads()
    {
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);

        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            "[data-a]{color:red}p::after{content:attr(data-b)}.data-c{background:url(data-d.png)}"));

        engine.ReferencedAttributeNames.Should().BeEquivalentTo("data-a", "data-b");
    }

    [TestMethod]
    public void Sheet_added_later_adds_its_names_to_the_same_set()
    {
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        var names = engine.ReferencedAttributeNames;
        names.Should().NotContain("data-a");

        engine.AddStyleSheet(CssParser.ParseStyleSheet("[data-a]{color:red}"));
        engine.AddStyleSheet(CssParser.ParseStyleSheet("p::after{content:attr(data-b)}"));

        names.Should().Contain(["data-a", "data-b"]);
    }

    [TestMethod]
    [DataRow("width:attr(data-a px)")]
    [DataRow("--size:attr(data-a px);width:var(--size)")]
    public void Inline_style_that_reads_an_attribute_names_it_once_cascaded(string inlineStyle)
    {
        var doc = new Document();
        var div = doc.CreateElement("div");
        doc.AppendChild(div);
        div.SetAttribute("style", inlineStyle);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);

        engine.Compute(div);

        engine.ReferencedAttributeNames.Should().Contain("data-a");
    }
}
