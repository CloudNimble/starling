// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Spec;

namespace Starling.Layout.Tests;

/// <summary>
/// <see href="https://www.w3.org/TR/css-lists-3/#auto-numbering">CSS Lists 3 §4</see>:
/// counters and their rendered text in generated content and markers.
/// </summary>
[TestClass]
public sealed class CounterLayoutTests
{
    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#nested-counters", section: "4.4")]
    public void Counters_join_every_nested_instance()
    {
        var root = Layout(
            "<body><ol><li>a</li><li>b<ol><li>c</li><li>d</li></ol></li><li>e</li></ol></body>",
            """ol { counter-reset: item } li { display: block; counter-increment: item } li::before { content: counters(item, ".") " " }""");

        GeneratedTexts(root).Should().Equal("1 ", "2 ", "2.1 ", "2.2 ", "3 ");
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#creating-a-counter", section: "4.4.1")]
    public void Sibling_resets_start_new_counters()
    {
        var root = Layout(
            "<body><div><p>a</p><p>b</p></div><div><p>c</p></div></body>",
            """div { counter-reset: c } p { counter-increment: c } p::before { content: counter(c) }""");

        GeneratedTexts(root).Should().Equal("1", "2", "1");
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#counter-properties", section: "4.1")]
    public void An_increment_without_a_reset_instantiates_the_counter()
    {
        var root = Layout(
            "<body><p>a</p><p>b</p><p>c</p></body>",
            """p { counter-increment: x 2 } p::before { content: counter(x, upper-roman) }""");

        GeneratedTexts(root).Should().Equal("II", "IV", "VI");
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#counter-properties", section: "4.1")]
    public void Counter_set_overrides_after_increments()
    {
        var root = Layout(
            "<body><h2>a</h2><h2 class=s>b</h2><h2>c</h2></body>",
            """body { counter-reset: sec } h2 { counter-increment: sec } h2.s { counter-set: sec 7 } h2::before { content: counter(sec) }""");

        GeneratedTexts(root).Should().Equal("1", "7", "8");
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#list-item-counter", section: "4.5")]
    [DataRow("<ol><li>a</li><li>b</li><li>c</li></ol>", new[] { "1. ", "2. ", "3. " })]
    [DataRow("<ol start=5><li>a</li><li>b</li></ol>", new[] { "5. ", "6. " })]
    [DataRow("<ol reversed><li>a</li><li>b</li><li>c</li></ol>", new[] { "3. ", "2. ", "1. " })]
    [DataRow("<ol start=5 reversed><li>a</li><li>b</li></ol>", new[] { "5. ", "4. " })]
    [DataRow("<ol><li value=10>a</li><li>b</li></ol>", new[] { "10. ", "11. " })]
    [DataRow("<ol><li>a</li><li style=display:none>b</li><li>c</li></ol>", new[] { "1. ", "2. " })]
    public void List_item_counter_numbers_markers(string list, string[] expected)
    {
        var root = Layout($"<body>{list}</body>");

        MarkerTexts(root).Should().Equal(expected);
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#list-item-counter", section: "4.5")]
    public void Marker_content_reads_the_list_item_counter()
    {
        var root = Layout(
            "<body><ol><li>a</li><li>b</li></ol></body>",
            """li::marker { content: "(" counter(list-item, lower-alpha) ") " }""");

        MarkerTexts(root).Should().Equal("(a) ", "(b) ");
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#list-item-counter", section: "4.5")]
    public void Any_list_item_element_gets_a_marker()
    {
        var root = Layout(
            "<body><div class=l>a</div><div class=l>b</div></body>",
            """.l { display: list-item; list-style-type: decimal }""");

        MarkerTexts(root).Should().Equal("1. ", "2. ");
    }

    [TestMethod]
    [Spec("css-counter-styles-3", "https://www.w3.org/TR/css-counter-styles-3/#the-counter-style-rule", section: "3")]
    public void Counter_style_rules_render_markers()
    {
        var root = Layout(
            "<body><ol><li>a</li><li>b</li></ol></body>",
            """@counter-style paren { system: numeric; symbols: "0" "1" "2" "3" "4" "5" "6" "7" "8" "9"; prefix: "("; suffix: ") " } ol { list-style-type: paren }""");

        MarkerTexts(root).Should().Equal("(1) ", "(2) ");
    }

    private static BlockBox Layout(string html, string? css = null)
    {
        var engine = new StyleEngine();
        if (css is not null)
        {
            engine.AddStyleSheet(CssParser.ParseStyleSheet(css, StyleOrigin.Author));
        }

        return new LayoutEngine(engine).LayoutDocument(HtmlParser.Parse(html), new Size(800, 600));
    }

    private static List<string> GeneratedTexts(Box.Box box)
    {
        var texts = new List<string>();
        Walk(box);
        return texts;

        void Walk(Box.Box node)
        {
            if (node is TextBox { TextNode: null } text)
            {
                texts.Add(text.Text);
            }

            foreach (var child in node.Children)
            {
                Walk(child);
            }
        }
    }

    private static List<string> MarkerTexts(Box.Box box)
    {
        var texts = new List<string>();
        Walk(box);
        return texts;

        void Walk(Box.Box node)
        {
            if (node is MarkerBox { Content: MarkerContent.Text text })
            {
                texts.Add(text.Value);
            }

            foreach (var child in node.Children)
            {
                Walk(child);
            }
        }
    }
}
