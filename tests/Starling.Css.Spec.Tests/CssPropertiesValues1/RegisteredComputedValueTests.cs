// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.PropertiesValues;
using Starling.Dom;

namespace Starling.Css.Spec.Tests.CssPropertiesValues1;

/// <summary>A registered custom property computes by its syntax: lengths are
/// absolute, colors resolved, calc simplified, and each list item computed.</summary>
[TestClass]
public sealed class RegisteredComputedValueTests
{
    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#calculation-of-computed-values", section: "2.4")]
    [SpecFact]
    [DataRow("<length>", "2em", "20px")]
    [DataRow("<length>", "calc(1in + 4px)", "100px")]
    [DataRow("<length>", "0", "0px")]
    [DataRow("<length>+", "1in 2em", "96px 20px")]
    [DataRow("<length>#", "1in,2em", "96px, 20px")]
    [DataRow("<length-percentage>", "10%", "10%")]
    [DataRow("<length-percentage>", "2em", "20px")]
    [DataRow("<number>", "calc(1 + 2)", "3")]
    [DataRow("<integer>", "calc(1 + 2)", "3")]
    [DataRow("<percentage>", "calc(10% * 2)", "20%")]
    [DataRow("<angle>", "1turn", "360deg")]
    [DataRow("<angle>", "calc(90deg * 2)", "180deg")]
    [DataRow("<time>", "500ms", "0.5s")]
    [DataRow("<resolution>", "96dpi", "1dppx")]
    [DataRow("<color>", "red", "rgb(255, 0, 0)")]
    [DataRow("<color>", "currentcolor", "currentcolor")]
    [DataRow("<color>#", "red, #00f", "rgb(255, 0, 0), rgb(0, 0, 255)")]
    [DataRow("<custom-ident>", "foo", "foo")]
    [DataRow("<string>", "\"a  b\"", "\"a  b\"")]
    [DataRow("<length> | auto", "auto", "auto")]
    [DataRow("<length> | auto", "3em", "30px")]
    [DataRow("<transform-function>", "translateX(2em)", "translateX(20px)")]
    public void A_registered_value_computes_by_its_syntax(string syntax, string specified, string expected)
    {
        var (_, child) = Styles(
            $"@property --x {{ syntax: \"{syntax}\"; inherits: false; initial-value: {Initial(syntax)}; }} "
            + $"p {{ font-size: 10px; --x: {specified} }}");

        child.GetPropertyValue("--x").Should().Be(expected);
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#calculation-of-computed-values", section: "2.4")]
    [SpecFact]
    public void A_child_inherits_the_computed_length_not_the_em_value()
    {
        var (parent, child) = Styles(
            "@property --x { syntax: \"<length>\"; inherits: true; initial-value: 0px; } "
            + "div { font-size: 10px; --x: 2em } p { font-size: 20px; width: var(--x) }");

        parent.GetPropertyValue("--x").Should().Be("20px");
        child.GetPropertyValue("--x").Should().Be("20px");
        child.GetPropertyValue("width").Should().Be("20px");
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#initial-value-descriptor", section: "3.3")]
    [SpecFact]
    public void The_initial_value_computes_by_its_syntax()
    {
        var (_, child) = Styles("@property --x { syntax: \"<length>\"; inherits: false; initial-value: 1in; }");

        child.GetPropertyValue("--x").Should().Be("96px");
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#calculation-of-computed-values", section: "2.4")]
    [SpecFact]
    [DataRow("<url>", "url(a.png)", "url(\"https://example.test/page/a.png\")")]
    [DataRow("<url>", "url(\"../b.png\")", "url(\"https://example.test/b.png\")")]
    [DataRow("<image>", "url(a.png)", "url(\"https://example.test/page/a.png\")")]
    [DataRow("<image>", "linear-gradient(red, blue)", "linear-gradient(red, blue)")]
    public void A_url_in_a_style_attribute_computes_against_the_document_base(string syntax, string specified, string expected)
    {
        var doc = new Document();
        doc.SetUrl(Url.UrlParser.Parse("https://example.test/page/index.html").Value, aboutBaseUrl: null);
        var p = doc.CreateElement("p");
        doc.AppendChild(p);
        p.SetAttribute("style", $"--x: {specified}");
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            $"@property --x {{ syntax: \"{syntax}\"; inherits: false; initial-value: {Initial(syntax)}; }}"));

        engine.Compute(p).GetPropertyValue("--x").Should().Be(expected);
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#calculation-of-computed-values", section: "2.4")]
    [SpecFact]
    public void A_url_in_a_fetched_style_sheet_computes_against_the_sheet_and_children_inherit_it()
    {
        var doc = new Document();
        doc.SetUrl(Url.UrlParser.Parse("https://example.test/page/index.html").Value, aboutBaseUrl: null);
        var div = doc.CreateElement("div");
        var p = doc.CreateElement("p");
        doc.AppendChild(div);
        div.AppendChild(p);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            "@property --x { syntax: \"<url>\"; inherits: true; initial-value: url(\"data:,\"); } div { --x: url(img/a.png) }")
            with
        { BaseUrl = Url.UrlParser.Parse("https://cdn.example.test/css/site.css").Value });

        engine.Compute(div).GetPropertyValue("--x").Should().Be("url(\"https://cdn.example.test/css/img/a.png\")");
        engine.Compute(p).GetPropertyValue("--x").Should().Be("url(\"https://cdn.example.test/css/img/a.png\")");
    }

    private static string Initial(string syntax) => syntax switch
    {
        "<color>" or "<color>#" => "black",
        "<custom-ident>" => "none",
        "<string>" => "\"\"",
        "<angle>" => "0deg",
        "<time>" => "0s",
        "<resolution>" => "1dppx",
        "<number>" or "<integer>" => "0",
        "<percentage>" => "0%",
        "<transform-function>" => "scale(1)",
        "<url>" or "<image>" => "url(\"data:,\")",
        _ => "0px",
    };

    private static (ComputedStyle Parent, ComputedStyle Child) Styles(string css)
    {
        var doc = new Document();
        var div = doc.CreateElement("div");
        var p = doc.CreateElement("p");
        doc.AppendChild(div);
        div.AppendChild(p);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return (engine.Compute(div), engine.Compute(p));
    }
}
