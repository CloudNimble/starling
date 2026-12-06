using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Media;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Spec;
using Starling.Css.PropertiesValues;
namespace Starling.Css.Tests;

[TestClass]
public sealed class StyleEngineResolutionTests
{
    private static (Document doc, Element el, StyleEngine engine) Setup(string css)
    {
        var doc = new Document();
        var el = doc.CreateElement("div");
        doc.AppendChild(el);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return (doc, el, engine);
    }

    [TestMethod]
    public void Em_resolves_against_computed_font_size()
    {
        var (_, el, engine) = Setup("div { font-size: 20px; margin: 2em; }");
        var style = engine.Compute(el);
        style.GetLength(PropertyId.MarginTop).Should().Be(new CssLength(40, CssLengthUnit.Px));
    }

    [TestMethod]
    [Spec("css-values-4", "https://drafts.csswg.org/css-values-4/", "#rem")]
    public void Rem_resolves_against_root_font_size()
    {
        // Chrome: the root's own font-size resolves rem against the initial
        // 16px; its other properties and every descendant use its computed size.
        var doc = new Document();
        var root = doc.CreateElement("html");
        var child = doc.CreateElement("div");
        doc.AppendChild(root);
        root.AppendChild(child);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            "html { font-size: 1.25rem; padding: 1rem; } div { font-size: 32px; padding: 2rem; width: calc(50% + 1rem); }"));

        var rootStyle = engine.Compute(root);
        var childStyle = engine.Compute(child);

        rootStyle.GetLength(PropertyId.FontSize).Should().Be(new CssLength(20, CssLengthUnit.Px));
        rootStyle.GetLength(PropertyId.PaddingTop).Should().Be(new CssLength(20, CssLengthUnit.Px));
        childStyle.GetLength(PropertyId.PaddingTop).Should().Be(new CssLength(40, CssLengthUnit.Px));
        childStyle.Get(PropertyId.Width).ToString().Should().Contain("20px");
    }

    [TestMethod]
    public void Vw_resolves_against_viewport()
    {
        var (_, el, engine) = Setup("div { width: 50vw; }");
        engine.MediaContext = MediaContext.Default with { ViewportWidthPx = 1000 };
        var style = engine.Compute(el);
        style.GetLength(PropertyId.Width).Should().Be(new CssLength(500, CssLengthUnit.Px));
    }

    [TestMethod]
    public void Vh_resolves_against_viewport()
    {
        var (_, el, engine) = Setup("div { height: 100vh; }");
        engine.MediaContext = MediaContext.Default with { ViewportHeightPx = 800 };
        var style = engine.Compute(el);
        style.GetLength(PropertyId.Height).Should().Be(new CssLength(800, CssLengthUnit.Px));
    }

    [TestMethod]
    public void Lh_resolves_against_line_height()
    {
        // line-height defaults to font-size * 1.2 in our context — 16 * 1.2 = 19.2
        var (_, el, engine) = Setup("div { padding-top: 1lh; }");
        var style = engine.Compute(el);
        style.GetLength(PropertyId.PaddingTop).Value.Should().BeApproximately(19.2, 0.001);
    }

    [TestMethod]
    [Spec("css-values-4", "https://drafts.csswg.org/css-values-4/", "#lh")]
    [DataRow("div { line-height: 30px; padding-top: 1lh; }", 30)]
    [DataRow("div { font-size: 10px; line-height: 2; padding-top: 1lh; }", 20)]
    [DataRow("div { font-size: 20px; line-height: 150%; padding-top: 1lh; }", 30)]
    [DataRow("div { font-size: 10px; line-height: 2em; padding-top: 1lh; }", 20)]
    [DataRow("html { font-size: 10px; line-height: 3; } div { line-height: 1lh; padding-top: 1lh; }", 30)]
    [DataRow("html { line-height: 25px; } div { font-size: 1lh; padding-top: 1em; }", 25)]
    [DataRow("html { line-height: 40px; } div { line-height: 10px; padding-top: 1rlh; }", 40)]
    [DataRow("html { line-height: 40px; padding-top: 1rlh; }", 40)]
    [DataRow("html { line-height: 2rlh; padding-top: 1lh; }", 38.4)]
    [DataRow("html { font-size: 1rlh; padding-top: 1em; }", 19.2)]
    [DataRow("html { font-size: 20px; line-height: 2rem; padding-top: 1lh; }", 40)]
    [DataRow("html { font-size: 2rem; padding-top: 1rem; }", 32)]
    public void Lh_and_rlh_resolve_against_the_computed_line_height(string css, double expected)
    {
        // lh in font-size and line-height names the parent's line height.
        // On the root, rlh in font-size and line-height and rem in font-size
        // name the initial values; elsewhere they name the root's own.
        var doc = new Document();
        var root = doc.CreateElement("html");
        var child = doc.CreateElement("div");
        doc.AppendChild(root);
        root.AppendChild(child);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));

        var target = css.StartsWith("html", StringComparison.Ordinal) && !css.Contains("div", StringComparison.Ordinal) ? root : child;
        engine.Compute(target).GetLength(PropertyId.PaddingTop).Value.Should().BeApproximately(expected, 0.001);
    }

    [TestMethod]
    public void Calc_with_vh_and_px_resolves_to_pixels()
    {
        var (_, el, engine) = Setup("div { height: calc(100vh - 80px); }");
        engine.MediaContext = MediaContext.Default with { ViewportHeightPx = 800 };
        var style = engine.Compute(el);
        style.GetLength(PropertyId.Height).Should().Be(new CssLength(720, CssLengthUnit.Px));
    }

    [TestMethod]
    public void Calc_with_em_resolves_to_pixels()
    {
        var (_, el, engine) = Setup("div { font-size: 20px; margin: calc(2em + 10px); }");
        var style = engine.Compute(el);
        style.GetLength(PropertyId.MarginTop).Value.Should().Be(50);
    }

    [TestMethod]
    public void Min_max_clamp_resolve_through_engine()
    {
        var (_, el, engine) = Setup("div { width: clamp(100px, 50vw, 300px); }");
        engine.MediaContext = MediaContext.Default with { ViewportWidthPx = 200 };
        var style = engine.Compute(el);
        // 50vw at vw=200 = 100, so clamp(100, 100, 300) = 100
        style.GetLength(PropertyId.Width).Should().Be(new CssLength(100, CssLengthUnit.Px));
    }

    [TestMethod]
    public void Percentage_stays_symbolic_at_cascade_time()
    {
        var (_, el, engine) = Setup("div { width: 50%; }");
        var style = engine.Compute(el);
        // Without containing-block basis, percentage must NOT collapse to a length.
        style.Get(PropertyId.Width).Should().BeOfType<CssPercentage>();
    }

    [TestMethod]
    public void Attr_px_unit_resolves_against_element_attribute()
    {
        var (_, el, engine) = Setup("div { width: attr(data-w px); }");
        el.SetAttribute("data-w", "150");
        var style = engine.Compute(el);
        style.GetLength(PropertyId.Width).Should().Be(new CssLength(150, CssLengthUnit.Px));
    }

    [TestMethod]
    public void Attr_uses_fallback_when_attribute_missing()
    {
        var (_, el, engine) = Setup("div { width: attr(data-w px, 200px); }");
        var style = engine.Compute(el);
        style.GetLength(PropertyId.Width).Should().Be(new CssLength(200, CssLengthUnit.Px));
    }

    [TestMethod]
    public void Attr_with_color_type_resolves()
    {
        var (_, el, engine) = Setup("div { color: attr(data-color color, black); }");
        el.SetAttribute("data-color", "red");
        var style = engine.Compute(el);
        style.GetColor(PropertyId.Color).Should().Be(new CssColor(255, 0, 0));
    }

    [TestMethod]
    public void Font_size_em_resolves_against_parent_font_size()
    {
        var doc = new Document();
        var parent = doc.CreateElement("div");
        var child = doc.CreateElement("p");
        parent.AppendChild(child);
        doc.AppendChild(parent);

        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("""
            div { font-size: 20px; }
            p { font-size: 2em; }
            """));

        var style = engine.Compute(child);
        style.GetLength(PropertyId.FontSize).Should().Be(new CssLength(40, CssLengthUnit.Px));
    }

    [TestMethod]
    public void Em_in_child_resolves_against_own_font_size_not_parent()
    {
        var doc = new Document();
        var parent = doc.CreateElement("div");
        var child = doc.CreateElement("p");
        parent.AppendChild(child);
        doc.AppendChild(parent);

        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("""
            div { font-size: 20px; }
            p { font-size: 30px; margin: 1em; }
            """));

        var style = engine.Compute(child);
        // margin's em should use 30px, not 20px
        style.GetLength(PropertyId.MarginTop).Should().Be(new CssLength(30, CssLengthUnit.Px));
    }

    [TestMethod]
    public void Cqw_resolves_against_container_context()
    {
        var (_, el, engine) = Setup("div { width: 50cqw; }");
        engine.MediaContext = MediaContext.Default with { ViewportWidthPx = 400 };
        var style = engine.Compute(el);
        // With no real containment, the engine falls back to viewport as container.
        style.GetLength(PropertyId.Width).Value.Should().Be(200);
    }

    [TestMethod]
    public void Dvh_resolves_separately_from_vh()
    {
        var (_, el, engine) = Setup("div { height: 100dvh; }");
        engine.MediaContext = MediaContext.Default with { ViewportHeightPx = 600 };
        var style = engine.Compute(el);
        style.GetLength(PropertyId.Height).Value.Should().Be(600);
    }
}
