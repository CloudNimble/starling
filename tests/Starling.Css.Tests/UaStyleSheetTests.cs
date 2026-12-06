using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Tests;

/// <summary>
/// Sanity checks for the UA stylesheet's handling of legacy HTML4 elements
/// (center, font, nobr, tt, code, etc.) that real-world pages — notably
/// google.com — still rely on. The cascade engine wires these in by default,
/// so each test just sticks an element in a document, lets the engine compute
/// the style, and asserts the UA defaults made it through.
/// </summary>
[TestClass]
public sealed class UaStyleSheetTests
{
    [TestMethod]
    public void Center_element_gets_block_display_and_centered_text()
    {
        var doc = new Document();
        var center = doc.CreateElement("center");
        var p = doc.CreateElement("p");
        doc.AppendChild(center);
        center.AppendChild(p);

        var engine = new StyleEngine(new CustomPropertyRegistry());
        var style = engine.Compute(center);

        style.Get(PropertyId.Display).Should().Be(new CssKeyword("block"));
        style.Get(PropertyId.TextAlign).Should().Be(new CssKeyword("center"));
    }

    [TestMethod]
    public void Center_text_alignment_inherits_to_descendants()
    {
        // <center> works by inheritance: its text-align: center cascades into
        // the inline content the legacy page placed inside it.
        var doc = new Document();
        var center = doc.CreateElement("center");
        var p = doc.CreateElement("p");
        doc.AppendChild(center);
        center.AppendChild(p);

        var style = new StyleEngine(new CustomPropertyRegistry()).Compute(p);

        style.Get(PropertyId.TextAlign).Should().Be(new CssKeyword("center"));
    }

    [TestMethod]
    public void Nobr_element_disables_wrapping()
    {
        var doc = new Document();
        var nobr = doc.CreateElement("nobr");
        doc.AppendChild(nobr);

        var style = new StyleEngine(new CustomPropertyRegistry()).Compute(nobr);

        style.Get(PropertyId.WhiteSpace).Should().Be(new CssKeyword("nowrap"));
    }

    [TestMethod]
    public void Font_element_stays_inline()
    {
        var doc = new Document();
        var font = doc.CreateElement("font");
        doc.AppendChild(font);

        var style = new StyleEngine(new CustomPropertyRegistry()).Compute(font);

        style.Get(PropertyId.Display).Should().Be(new CssKeyword("inline"));
    }

    [TestMethod]
    public void Body_has_no_opaque_background()
    {
        // Per the HTML UA stylesheet, <body> is transparent — the white page
        // comes from the canvas, not from body. A UA `body { background: white }`
        // would paint over a dark theme set on the root element (e.g.
        // angular.dev's `html { background: var(--page-background) }`), hiding it
        // and leaving the page white. Keep body transparent so the root
        // element's background shows through.
        var doc = new Document();
        var body = doc.CreateElement("body");
        doc.AppendChild(body);

        var style = new StyleEngine(new CustomPropertyRegistry()).Compute(body);

        style.GetColor(PropertyId.BackgroundColor).A.Should().Be(0);
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html", "#the-page")]
    public void Body_inherits_font_and_color_set_on_the_root()
    {
        // The HTML UA stylesheet sets only margin on body, so font and color
        // set on html reach body and its text.
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(Parser.CssParser.ParseStyleSheet(
            "html { font-family: sans-serif; font-size: 20px; color: green; }"));

        var style = engine.Compute(body);

        style.Get(PropertyId.FontFamily).Should().Be(new CssKeyword("sans-serif"));
        style.Get(PropertyId.FontSize).Should().Be(new CssLength(20, CssLengthUnit.Px));
        style.GetColor(PropertyId.Color).Should().Be(new CssColor(0, 128, 0));
    }

    /// <summary>
    /// Computed values from the HTML rendering section's UA sheet, checked
    /// against Chrome's getComputedStyle. <paramref name="path"/> is a chain of
    /// nested elements; the last one is measured. An element may carry one
    /// attribute as <c>tag[name=value]</c>.
    /// </summary>
    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html", "#flow-content-3")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html", "#phrasing-content-3")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html", "#lists")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html", "#hidden-elements")]
    [DataRow("blockquote", "margin-left", "40px")]
    [DataRow("blockquote", "margin-top", "16px")]
    [DataRow("figure", "margin-right", "40px")]
    [DataRow("address", "font-style", "italic")]
    [DataRow("listing", "display", "block")]
    [DataRow("xmp", "white-space", "pre")]
    [DataRow("xmp", "font-family", "monospace")]
    [DataRow("search", "display", "block")]
    [DataRow("hgroup", "display", "block")]
    [DataRow("dialog", "display", "none")]
    [DataRow("dialog[open=]", "display", "block")]
    [DataRow("dialog[open=]", "position", "absolute")]
    [DataRow("div[popover=auto]", "display", "none")]
    [DataRow("datalist", "display", "none")]
    [DataRow("template", "display", "none")]
    [DataRow("dfn", "font-style", "italic")]
    [DataRow("var", "font-style", "italic")]
    [DataRow("small", "font-size", "13.333333333333334px")]
    [DataRow("big", "font-size", "19.2px")]
    [DataRow("sub", "vertical-align", "sub")]
    [DataRow("sup", "vertical-align", "super")]
    [DataRow("sup", "font-size", "13.333333333333334px")]
    [DataRow("mark", "background-color", "rgb(255, 255, 0)")]
    [DataRow("abbr[title=x]", "text-decoration-style", "dotted")]
    [DataRow("acronym[title=x]", "text-decoration-line", "underline")]
    [DataRow("a", "text-decoration-line", "none")]
    [DataRow("a[href=x]", "color", "rgb(0, 0, 238)")]
    [DataRow("a[href=x]", "text-decoration-line", "underline")]
    [DataRow("dir", "display", "block")]
    [DataRow("dir", "padding-left", "40px")]
    [DataRow("dl", "margin-top", "16px")]
    [DataRow("dd", "margin-left", "40px")]
    [DataRow("ul>li>ul", "margin-top", "0px")]
    [DataRow("ol>li>ol", "margin-bottom", "0px")]
    [DataRow("dl>dd>ul", "margin-top", "0px")]
    [DataRow("ul>li>dl", "margin-top", "0px")]
    [DataRow("ul>li>menu", "list-style-type", "circle")]
    [DataRow("ol>li>ul", "list-style-type", "circle")]
    [DataRow("ol>li>ul>li>dir", "list-style-type", "square")]
    [DataRow("ol[type=a]", "list-style-type", "lower-alpha")]
    [DataRow("ol[type=A]", "list-style-type", "upper-alpha")]
    [DataRow("ol[type=i]", "list-style-type", "lower-roman")]
    [DataRow("ul[type=square]", "list-style-type", "square")]
    public void Html_rendering_defaults_match_the_ua_sheet(string path, string property, string expected)
    {
        var doc = new Document();
        Node parent = doc;
        Element? last = null;
        foreach (var step in path.Split('>'))
        {
            var bracket = step.IndexOf('[');
            last = doc.CreateElement(bracket < 0 ? step : step[..bracket]);
            if (bracket >= 0)
            {
                var pair = step[(bracket + 1)..^1].Split('=');
                last.SetAttribute(pair[0], pair[1]);
            }

            parent.AppendChild(last);
            parent = last;
        }

        var style = new StyleEngine(new CustomPropertyRegistry()).Compute(last!);
        PropertyRegistry.TryGetPropertyId(property, out var id).Should().BeTrue();

        style.Get(id).ToString().Should().Be(expected);
    }

    [TestMethod]
    [DataRow("tt")]
    [DataRow("code")]
    [DataRow("kbd")]
    [DataRow("samp")]
    public void Monospace_legacy_tags_use_monospace_font(string tag)
    {
        var doc = new Document();
        var el = doc.CreateElement(tag);
        doc.AppendChild(el);

        var style = new StyleEngine(new CustomPropertyRegistry()).Compute(el);

        style.Get(PropertyId.FontFamily).Should().Be(new CssKeyword("monospace"));
    }
}
