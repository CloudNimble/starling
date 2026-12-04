using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Spec;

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

        var engine = new StyleEngine();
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

        var style = new StyleEngine().Compute(p);

        style.Get(PropertyId.TextAlign).Should().Be(new CssKeyword("center"));
    }

    [TestMethod]
    public void Anchor_gets_blue_color_and_underline()
    {
        var doc = new Document();
        var body = doc.CreateElement("body");
        var a = doc.CreateElement("a");
        doc.AppendChild(body);
        body.AppendChild(a);

        var style = new StyleEngine().Compute(a);

        // The `a` rule wins over `body { color: black }` because the body's
        // color reaches the anchor only through inheritance, which is weaker
        // than a direct rule on the element itself.
        style.GetColor(PropertyId.Color).Should().Be(new CssColor(0, 0, 255));
        style.Get(PropertyId.TextDecorationLine).Should().Be(new CssKeyword("underline"));
    }

    [TestMethod]
    public void Nobr_element_disables_wrapping()
    {
        var doc = new Document();
        var nobr = doc.CreateElement("nobr");
        doc.AppendChild(nobr);

        var style = new StyleEngine().Compute(nobr);

        style.Get(PropertyId.WhiteSpace).Should().Be(new CssKeyword("nowrap"));
    }

    [TestMethod]
    public void Font_element_stays_inline()
    {
        var doc = new Document();
        var font = doc.CreateElement("font");
        doc.AppendChild(font);

        var style = new StyleEngine().Compute(font);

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

        var style = new StyleEngine().Compute(body);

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
        var engine = new StyleEngine();
        engine.AddStyleSheet(Parser.CssParser.ParseStyleSheet(
            "html { font-family: sans-serif; font-size: 20px; color: green; }"));

        var style = engine.Compute(body);

        style.Get(PropertyId.FontFamily).Should().Be(new CssKeyword("sans-serif"));
        style.Get(PropertyId.FontSize).Should().Be(new CssLength(20, CssLengthUnit.Px));
        style.GetColor(PropertyId.Color).Should().Be(new CssColor(0, 128, 0));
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

        var style = new StyleEngine().Compute(el);

        style.Get(PropertyId.FontFamily).Should().Be(new CssKeyword("monospace"));
    }
}
