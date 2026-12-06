using AwesomeAssertions;
using Starling.Css.FontLoading;
using Starling.Css.Cascade;
using Starling.Html;
using Starling.Layout;
using Starling.Layout.Text;
using Starling.Paint.DisplayList;
using Starling.Spec;
using Starling.Css.PropertiesValues;
namespace Starling.Paint.Tests;

[TestClass]
public sealed class DisplayListBuilderTests
{
    private static Starling.Paint.DisplayList.DisplayList BuildList(string html, Size viewport)
    {
        var document = HtmlParser.Parse(html);
        var style = new StyleEngine(new CustomPropertyRegistry());
        var engine = new LayoutEngine(style, DefaultTextMeasurer.Instance);
        var root = engine.LayoutDocument(document, viewport);
        return new DisplayListBuilder().Build(root);
    }

    [TestMethod]
    public void Plain_text_produces_at_least_one_draw_text_item()
    {
        var dl = BuildList("<body><p>hello</p></body>", new Size(800, 600));

        dl.Items.OfType<DrawText>().Should().NotBeEmpty();
        dl.Items.OfType<DrawText>().First().Text.Should().Be("hello");
    }

    [TestMethod]
    public void Background_color_appears_as_fill_rect()
    {
        var dl = BuildList(
            "<body><div style=\"background-color: #ff0000\">hi</div></body>",
            new Size(400, 300));

        dl.Items.OfType<FillRect>()
            .Should().Contain(r => r.Color.R == 255 && r.Color.G == 0 && r.Color.B == 0);
    }

    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visuren.html#anonymous-block-level", section: "9.2.1.1")]
    public void Anonymous_block_does_not_repaint_the_containers_background()
    {
        // A flex (or inline-flex) container whose only child is bare text wraps
        // that text in an anonymous block. Per CSS 2.2 §9.2.1.1 an anonymous
        // box's non-inherited properties (background, border, …) take their
        // initial values — so the anonymous wrapper must NOT re-paint the
        // container's background. With a semi-transparent fill the double-paint
        // was visible as a brighter rectangle behind the text (the netclaw.dev
        // "Open source · Apache 2.0" pill and the "Search docs" field).
        var dl = BuildList(
            "<body><div style=\"display:flex; background-color: rgba(255,0,0,0.5); padding:6px 18px\">hi there</div></body>",
            new Size(400, 300));

        dl.Items.OfType<FillRect>()
            .Count(r => r.Color.R == 255 && r.Color.G == 0 && r.Color.B == 0)
            .Should().Be(1);
    }

    [TestMethod]
    public void Wrapped_text_produces_multiple_draw_text_items_on_different_lines()
    {
        var dl = BuildList(
            "<body><p>one two three four five six seven eight nine ten</p></body>",
            new Size(120, 600));

        var lines = dl.Items.OfType<DrawText>().Select(d => d.BaselineY).Distinct().ToList();
        lines.Should().HaveCountGreaterThan(1);
    }

    [TestMethod]
    public void Empty_document_yields_no_text_items()
    {
        var dl = BuildList("<body></body>", new Size(400, 300));
        dl.Items.OfType<DrawText>().Should().BeEmpty();
    }

    [TestMethod]
    public void Font_family_list_is_carried_onto_draw_text()
    {
        // The font-family value parser preserves case for ident family names
        // and lowercases only the generic keywords ("sans-serif" et al.).
        var dl = BuildList(
            "<body><p style=\"font-family: 'Helvetica Neue', Helvetica, sans-serif\">styled</p></body>",
            new Size(400, 300));

        var text = dl.Items.OfType<DrawText>().First();
        text.Font.Families.Should().Equal("Helvetica Neue", "Helvetica", "sans-serif");
    }

    [TestMethod]
    public void Multi_word_unquoted_family_is_joined_with_spaces()
    {
        var dl = BuildList(
            "<body><p style=\"font-family: Open Sans\">styled</p></body>",
            new Size(400, 300));

        var text = dl.Items.OfType<DrawText>().First();
        text.Font.Families.Should().Equal("Open Sans");
    }

    [TestMethod]
    public void Font_weight_is_the_draw_text_weight()
    {
        var dl = BuildList(
            "<body><p style=\"font-weight: 700\">heavy</p></body>",
            new Size(400, 300));

        dl.Items.OfType<DrawText>().Should().OnlyContain(t => t.Font.Selection.Weight == 700);
    }

    [TestMethod]
    public void Italic_style_is_the_draw_text_style()
    {
        var dl = BuildList(
            "<body><em>slanted</em></body>",
            new Size(400, 300));

        dl.Items.OfType<DrawText>().Should().Contain(t => t.Font.Selection.Style.Kind == FontStyleKind.Italic);
    }

    [TestMethod]
    public void Underlined_link_emits_text_and_underline_decoration()
    {
        // UA stylesheet: :link { color: #0000ee } and :any-link { text-decoration:
        // underline }. The underline is a typed decoration primitive, colored with
        // the link's currentColor.
        var dl = BuildList("<body><a href=\"/next\">go next</a></body>", new Size(400, 300));

        dl.Items.OfType<DrawText>().Should().Contain(d => d.Text.Contains("go", StringComparison.Ordinal));
        dl.Items.OfType<DrawTextDecoration>().Should().Contain(d =>
            d.Lines.HasFlag(TextDecorationLines.Underline)
            && d.Color.B == 238 && d.Color.R == 0 && d.Color.G == 0
            && d.Width > 0);
    }

    [TestMethod]
    public void Underline_decoration_no_longer_emitted_as_fill_rect()
    {
        // Regression: the old FillRect underline hack is gone. No 1–2px tall
        // link-colored fill should be emitted for an underlined link.
        var dl = BuildList("<body><a href=\"/next\">go next</a></body>", new Size(400, 300));

        dl.Items.OfType<FillRect>().Should().NotContain(r =>
            r.Color.B == 238 && r.Color.R == 0 && r.Color.G == 0 && r.Bounds.Height <= 2);
    }

    [TestMethod]
    [Spec("css-text-decor-3", "https://www.w3.org/TR/css-text-decor-3/#line-decoration", section: "2")]
    public void Decoration_propagates_to_in_flow_inline_descendants_but_not_atomic_or_out_of_flow_ones()
    {
        var dl = BuildList(
            """
            <body>
            <div><a href="#" style="display:inline-block"><span>linkspan</span></a></div>
            <p><u><b>boldu</b></u> <a href="#"><span style="color:red">redspan</span></a></p>
            <p><u>aa <span style="display:inline-block">blockish</span><span style="position:absolute">absolute</span></u></p>
            </body>
            """,
            new Size(600, 300));

        var texts = dl.Items.OfType<DrawText>().ToList();
        var decorations = dl.Items.OfType<DrawTextDecoration>().ToList();
        List<DrawTextDecoration> Under(string word)
        {
            var text = texts.Single(t => t.Text == word);
            return [.. decorations.Where(d => Math.Abs(d.X - text.X) < 0.01 && Math.Abs(d.BaselineY - text.BaselineY) < 0.01)];
        }

        Under("linkspan").Should().ContainSingle(d => d.Lines == TextDecorationLines.Underline && d.Color.B == 238 && d.Color.R == 0);
        Under("boldu").Should().ContainSingle(d => d.Lines == TextDecorationLines.Underline);

        // The decorating box (the link) gives the color, not the red span.
        Under("redspan").Should().ContainSingle(d => d.Color.B == 238 && d.Color.R == 0);

        Under("aa").Should().ContainSingle();
        Under("blockish").Should().BeEmpty("decorations do not propagate into atomic inlines");
        Under("absolute").Should().BeEmpty("decorations do not propagate to out-of-flow descendants");
    }

    [TestMethod]
    [Spec("css-text-decor-3", "https://www.w3.org/TR/css-text-decor-3/#line-decoration", section: "2")]
    [Spec("css-text-3", "https://www.w3.org/TR/css-text-3/#white-space-phase-2", section: "4.1.2")]
    public void Underline_runs_through_spaces_between_words_but_not_a_space_at_a_line_end()
    {
        var dl = BuildList(
            """
            <body style="margin:0">
            <p style="margin:0"><a href="#">aa <span>bb</span> cc</a></p>
            <p style="margin:0; width:60px"><u>dddd eeee</u></p>
            </body>
            """,
            new Size(600, 300));

        var texts = dl.Items.OfType<DrawText>().ToList();
        var lines = dl.Items.OfType<DrawTextDecoration>()
            .GroupBy(d => d.BaselineY)
            .Select(g => g.OrderBy(d => d.X).ToList())
            .ToList();

        List<DrawTextDecoration> LineOf(string word)
        {
            var text = texts.Single(t => t.Text == word);
            return lines.Single(l => Math.Abs(l[0].BaselineY - text.BaselineY) < 0.01);
        }

        // One continuous underline from "aa" to "cc".
        var link = LineOf("aa");
        link[0].X.Should().BeApproximately(texts.Single(t => t.Text == "aa").X, 0.01);
        for (var i = 1; i < link.Count; i++)
        {
            link[i].X.Should().BeApproximately(link[i - 1].X + link[i - 1].Width, 0.01, "no gap between words");
        }

        var cc = texts.Single(t => t.Text == "cc");
        (link[^1].X + link[^1].Width).Should().BeApproximately(cc.X + dl.Items.OfType<DrawTextDecoration>().Single(d => Math.Abs(d.X - cc.X) < 0.01).Width, 0.01);

        // "dddd" wraps away from "eeee": its trailing space ends the line and is not underlined.
        LineOf("dddd").Should().ContainSingle();
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#phrasing-content-3", section: "15.3.4")]
    public void S_strike_and_del_are_struck_through()
    {
        var dl = BuildList("<body><s>one</s> <strike>two</strike> <del>three</del></body>", new Size(600, 300));

        var texts = dl.Items.OfType<DrawText>().ToList();
        foreach (var word in new[] { "one", "two", "three" })
        {
            var text = texts.Single(t => t.Text == word);
            dl.Items.OfType<DrawTextDecoration>().Should().Contain(
                d => Math.Abs(d.X - text.X) < 0.01 && d.Lines == TextDecorationLines.LineThrough, word);
        }
    }

    [TestMethod]
    public void Line_through_emits_line_through_decoration()
    {
        var dl = BuildList(
            "<body><span style=\"text-decoration: line-through\">struck</span></body>",
            new Size(400, 300));

        dl.Items.OfType<DrawTextDecoration>().Should().Contain(d =>
            d.Lines.HasFlag(TextDecorationLines.LineThrough));
    }

    [TestMethod]
    public void Overline_emits_overline_decoration()
    {
        var dl = BuildList(
            "<body><span style=\"text-decoration: overline\">topped</span></body>",
            new Size(400, 300));

        dl.Items.OfType<DrawTextDecoration>().Should().Contain(d =>
            d.Lines.HasFlag(TextDecorationLines.Overline));
    }

    [TestMethod]
    public void Decoration_color_overrides_text_color()
    {
        var dl = BuildList(
            "<body><span style=\"color: black; text-decoration: underline; text-decoration-color: red\">x</span></body>",
            new Size(400, 300));

        dl.Items.OfType<DrawTextDecoration>().Should().Contain(d =>
            d.Lines.HasFlag(TextDecorationLines.Underline)
            && d.Color.R == 255 && d.Color.G == 0 && d.Color.B == 0);
    }

    [TestMethod]
    public void Decoration_color_defaults_to_current_color()
    {
        var dl = BuildList(
            "<body><span style=\"color: green; text-decoration: underline\">x</span></body>",
            new Size(400, 300));

        // green = rgb(0, 128, 0) per CSS named colors.
        dl.Items.OfType<DrawTextDecoration>().Should().Contain(d =>
            d.Color.R == 0 && d.Color.G == 128 && d.Color.B == 0);
    }

    [TestMethod]
    public void Decoration_style_dashed_is_carried_through()
    {
        var dl = BuildList(
            "<body><span style=\"text-decoration: underline dashed\">x</span></body>",
            new Size(400, 300));

        dl.Items.OfType<DrawTextDecoration>().Should().Contain(d =>
            d.Style == TextDecorationStyleKind.Dashed);
    }

    [TestMethod]
    public void Decoration_thickness_is_honored()
    {
        var dl = BuildList(
            "<body><span style=\"text-decoration: underline; text-decoration-thickness: 4px\">x</span></body>",
            new Size(400, 300));

        dl.Items.OfType<DrawTextDecoration>().Should().Contain(d =>
            Math.Abs(d.Thickness - 4d) < 0.01);
    }

    [TestMethod]
    public void Text_shadow_emits_shadow_layer_beneath_text()
    {
        var dl = BuildList(
            "<body><span style=\"text-shadow: 2px 3px 1px gray\">shadowed</span></body>",
            new Size(400, 300));

        var items = dl.Items;
        var shadowIndex = items.ToList().FindIndex(i => i is DrawTextShadow);
        var textIndex = items.ToList().FindIndex(i => i is DrawText t && t.Text.Contains("shadow", StringComparison.Ordinal));

        shadowIndex.Should().BeGreaterThanOrEqualTo(0);
        textIndex.Should().BeGreaterThanOrEqualTo(0);
        // The shadow paints before (beneath) the glyphs.
        shadowIndex.Should().BeLessThan(textIndex);

        dl.Items.OfType<DrawTextShadow>().Should().Contain(s =>
            Math.Abs(s.OffsetX - 2d) < 0.01 && Math.Abs(s.OffsetY - 3d) < 0.01 && Math.Abs(s.Blur - 1d) < 0.01);
    }
}
