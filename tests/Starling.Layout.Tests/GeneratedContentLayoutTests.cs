using AwesomeAssertions;
using Starling.Css;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests;

[TestClass]
[Spec("css-content-3", "https://www.w3.org/TR/css-content-3/")]
[Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/")]
public sealed class GeneratedContentLayoutTests
{
    private static BlockBox Layout(string html, string? css = null)
    {
        var engine = new StyleEngine(new CustomPropertyRegistry());
        if (css is not null)
        {
            engine.AddStyleSheet(CssParser.ParseStyleSheet(css, StyleOrigin.Author));
        }

        return new LayoutEngine(engine).LayoutDocument(HtmlParser.Parse(html), new Size(800, 600));
    }

    private static IEnumerable<TextBox> TextBoxes(Box.Box box)
    {
        if (box is TextBox tb) { yield return tb; yield break; }
        foreach (var child in box.Children)
        {
            foreach (var inner in TextBoxes(child))
            {
                yield return inner;
            }
        }
    }

    private static List<string> Fragments(Box.Box root)
        => TextBoxes(root).SelectMany(tb => tb.Fragments.Select(f => f.Text)).ToList();

    private static List<string> MarkerTexts(Box.Box root)
        => TextBoxes(root).Select(tb => tb.Text).Concat(ListMarkers(root).Select(MarkerText)).ToList();

    private static IEnumerable<MarkerBox> ListMarkers(Box.Box box)
    {
        if (box is MarkerBox marker)
        {
            yield return marker;
        }

        foreach (var nested in box.Children.SelectMany(ListMarkers))
        {
            yield return nested;
        }
    }

    private static string MarkerText(MarkerBox marker) => marker.Content switch
    {
        MarkerContent.Text text => text.Value,
        MarkerContent.Symbol { Shape: MarkerSymbol.Disc } => ListMarkerDisc,
        var other => other.ToString()!,
    };

    [TestMethod]
    public void Before_content_yields_a_leading_fragment()
    {
        var root = Layout("<body><p>body</p></body>", "p::before { content: \"x\"; }");
        var texts = MarkerTexts(root);
        texts.Should().Contain("x");
        // The generated "x" should precede the element's own text.
        var frags = Fragments(root);
        var idxX = frags.FindIndex(t => t.Contains('x'));
        var idxBody = frags.FindIndex(t => t.Contains("body"));
        idxX.Should().BeGreaterThanOrEqualTo(0);
        idxBody.Should().BeGreaterThanOrEqualTo(0);
        idxX.Should().BeLessThan(idxBody);
    }

    [TestMethod]
    public void Content_none_suppresses_the_pseudo_box()
    {
        var root = Layout("<body><p>body</p></body>", "p::before { content: none; }");
        MarkerTexts(root).Should().NotContain(t => t == "none");
        // Only the element's own text exists; no generated fragment.
        Fragments(root).Should().NotContain(t => t.Contains("none"));
    }

    [TestMethod]
    public void After_content_yields_a_trailing_fragment()
    {
        var root = Layout("<body><p>hi</p></body>", "p::after { content: \"!\"; }");
        var frags = Fragments(root);
        frags.FindIndex(t => t.Contains('!')).Should()
            .BeGreaterThan(frags.FindIndex(t => t.Contains("hi")));
    }

    [TestMethod]
    public void Content_attr_reflects_the_attribute_value()
    {
        var root = Layout("<body><p data-x=\"PFX\">y</p></body>", "p::before { content: attr(data-x); }");
        MarkerTexts(root).Should().Contain("PFX");
    }

    [TestMethod]
    public void Ol_of_three_li_yields_decimal_markers()
    {
        var root = Layout("<body><ol><li>a</li><li>b</li><li>c</li></ol></body>");
        var markers = MarkerTexts(root);
        markers.Should().Contain("1. ");
        markers.Should().Contain("2. ");
        markers.Should().Contain("3. ");
    }

    [TestMethod]
    public void Ul_li_yields_a_disc_marker()
    {
        var root = Layout("<body><ul><li>a</li></ul></body>");
        MarkerTexts(root).Should().Contain(t => t.Contains(ListMarkerDisc));
    }

    [TestMethod]
    public void List_style_type_none_removes_markers()
    {
        var root = Layout("<body><ul><li>a</li></ul></body>", "li { list-style-type: none; }");
        MarkerTexts(root).Should().NotContain(t => t.Contains(ListMarkerDisc));
        MarkerTexts(root).Should().NotContain(t => t.StartsWith("1."));
    }

    [TestMethod]
    public void Upper_roman_list_numbers_with_roman_markers()
    {
        var root = Layout("<body><ol><li>a</li><li>b</li><li>c</li><li>d</li></ol></body>", "ol { list-style-type: upper-roman; }");
        var markers = MarkerTexts(root);
        markers.Should().Contain("I. ");
        markers.Should().Contain("IV. ");
    }

    [TestMethod]
    public void Ol_start_attribute_offsets_the_first_ordinal()
    {
        var root = Layout("<body><ol start=\"5\"><li>a</li><li>b</li></ol></body>");
        var markers = MarkerTexts(root);
        markers.Should().Contain("5. ");
        markers.Should().Contain("6. ");
    }

    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS2/visuren.html#inline-formatting", section: "9.4.2")]
    public void Absolutely_positioned_pseudo_elements_around_a_block_add_no_lines()
    {
        // Google's Sign in button: absolute ::before and ::after flank a block
        // label. They are out of flow, so the anonymous blocks that hold them
        // contain no in-flow content and take no height.
        var root = Layout(
            "<body><a id=\"t\"><span style=\"display:block\">Sign in</span></a></body>",
            "body { line-height: 18px } #t { display: inline-block; position: relative } #t::before, #t::after { content: \"\"; position: absolute; inset: 0 }");

        Find(root, "t")!.Frame.Height.Should().BeApproximately(18, 0.5);
    }

    [TestMethod]
    [Spec("css-pseudo-4", "https://drafts.csswg.org/css-pseudo-4/#generated-content", section: "2.1")]
    public void Block_level_pseudo_elements_fill_the_containing_block()
    {
        // Chrome: the block, flex, grid and non-empty block pseudo-elements are
        // 300x10 and push the text down; an inline-block one keeps its width,
        // and an inline one in a flex container becomes a 30px flex item.
        var root = Layout(
            """
            <body><div id=a class=p>a</div><div id=b class=p>b</div><div id=c class=p>c</div><div id=d class=p>d</div>
            <div id=e class=p>e</div><div id=f class=p>f</div><div id=h class=p style="display:flex"><span>h</span></div></body>
            """,
            """
            body { margin: 0; font: 14px/16px sans-serif } .p { width: 300px }
            .p::before, .p::after { height: 10px; content: "" }
            #a::before { display: block } #b::before { display: flex } #c::before { display: grid }
            #d::before { display: inline-block; width: 20px } #e::before { display: block; content: "x" }
            #f::after { display: block } #h::before { width: 30px }
            """);

        foreach (var id in new[] { "a", "b", "c", "e", "f" })
        {
            var box = Find(root, id)!;
            box.Frame.Height.Should().Be(26, id);
            box.Children.Select(child => (child.Frame.Width, child.Frame.Height)).Should().Contain((300d, 10d), id);
        }

        Find(root, "d")!.Frame.Height.Should().Be(16);
        Find(root, "h")!.Children[0].Frame.Width.Should().Be(30);
    }

    private static Box.Box? Find(Box.Box node, string id)
        => node.Element?.Id == id ? node : node.Children.Select(c => Find(c, id)).FirstOrDefault(b => b is not null);

    // U+2022 BULLET — the disc glyph the marker generator emits.
    private const string ListMarkerDisc = "•";
}
