// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Layout.Text;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests;

/// <summary>
/// Script-forced layouts lay the same document out again with a new style
/// engine after each batch of writes. Each layout must give what a layout of
/// the current document from scratch gives.
/// </summary>
[TestClass]
public sealed class RetainedCascadeTests
{
    private static readonly Size Viewport = new(800, 600);

    private static BlockBox Relayout(Document document, StyleSheet sheet, ITextMeasurer? measurer = null)
    {
        var style = new StyleEngine(new CustomPropertyRegistry());
        style.AddStyleSheet(sheet);
        return new LayoutEngine(style, measurer).LayoutDocument(document, Viewport);
    }

    private static double Width(BlockBox root, string id)
        => Find(root, id)?.Frame.Width ?? throw new AssertFailedException($"no box for #{id}");

    private static Box.Box? Find(Box.Box box, string id)
    {
        if (box.Element?.GetAttribute("id") == id)
        {
            return box;
        }

        foreach (var child in box.Children)
        {
            if (Find(child, id) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static Document Parse(string body) => HtmlParser.Parse($"<body style=\"margin:0\">{body}</body>");

    [TestMethod]
    public void Inline_style_write_restyles_the_element_and_its_descendants()
    {
        var sheet = CssParser.ParseStyleSheet(".c { width: 10em; height: 1px; }");
        var document = Parse("<div id=p style=\"font-size:10px\"><div><div id=c class=c></div></div></div>");
        Width(Relayout(document, sheet), "c").Should().Be(100);

        document.GetElementById("p")!.SetAttribute("style", "font-size:20px");
        Width(Relayout(document, sheet), "c").Should().Be(200, "the grandchild inherits the new font size");

        document.GetElementById("p")!.SetAttribute("style", "font-size:30px");
        Width(Relayout(document, sheet), "c").Should().Be(300);
    }

    [TestMethod]
    public void Inline_style_write_reaches_a_sibling_selected_on_the_style_attribute()
    {
        var sheet = CssParser.ParseStyleSheet(
            ".s { width: 10px; height: 1px; } [style*=\"wide\"] + .s { width: 50px; }");
        var document = Parse("<div id=a style=\"--x:narrow\"></div><div id=s class=s></div>");
        Width(Relayout(document, sheet), "s").Should().Be(10);

        document.GetElementById("a")!.SetAttribute("style", "--x:wide");
        Width(Relayout(document, sheet), "s").Should().Be(50);
    }

    [TestMethod]
    public void Class_write_after_an_inline_style_write_restyles_the_sibling()
    {
        var sheet = CssParser.ParseStyleSheet(".s { width: 10px; height: 1px; } .on + .s { width: 50px; }");
        var document = Parse("<div id=a></div><div id=s class=s></div>");
        Relayout(document, sheet);

        document.GetElementById("a")!.SetAttribute("style", "height:5px");
        Width(Relayout(document, sheet), "s").Should().Be(10);

        document.GetElementById("a")!.SetAttribute("style", "height:6px");
        document.GetElementById("a")!.SetAttribute("class", "on");
        Width(Relayout(document, sheet), "s").Should().Be(50);
    }

    [TestMethod]
    public void Inserted_element_restyles_the_following_sibling()
    {
        var sheet = CssParser.ParseStyleSheet(".s { width: 10px; height: 1px; } .x + .s { width: 50px; }");
        var document = Parse("<div id=a></div><div id=s class=s></div>");
        var x = document.CreateElement("div");
        x.SetAttribute("class", "x");
        Relayout(document, sheet);

        document.GetElementById("a")!.SetAttribute("style", "height:5px");
        Relayout(document, sheet);

        document.GetElementById("s")!.ParentNode!.InsertBefore(x, document.GetElementById("s"));
        Width(Relayout(document, sheet), "s").Should().Be(50);
    }

    [TestMethod]
    public void New_rules_apply_without_a_document_write()
    {
        var document = Parse("<div id=s></div>");
        Width(Relayout(document, CssParser.ParseStyleSheet("#s { width: 10px; height: 1px; }")), "s").Should().Be(10);
        Width(Relayout(document, CssParser.ParseStyleSheet("#s { width: 40px; height: 1px; }")), "s").Should().Be(40);
    }

    [TestMethod]
    public void Layout_after_an_aborted_layout_matches_a_layout_from_scratch()
    {
        var sheet = CssParser.ParseStyleSheet("""
            .row { display: flex; width: 800px; }
            #a { flex: none; height: 1px; }
            #c { flex: 1; container-type: inline-size; }
            #k { width: 10px; font-size: 10px; }
            @container (min-width: 300px) { #k { width: 50px; font-size: 30px; } }
            """);
        var document = Parse(
            "<div class=row><div id=a style=\"width:700px\"></div><div id=c><div id=k>x</div></div></div>");
        Width(Relayout(document, sheet), "k").Should().Be(10);

        // The container grows to 400px, and the layout stops while it lays out
        // the text restyled for that size.
        document.GetElementById("a")!.SetAttribute("style", "width:400px");
        var stopAtLargeText = new StopAtFontSize(30);
        FluentActions.Invoking(() => Relayout(document, sheet, stopAtLargeText))
            .Should().Throw<OperationCanceledException>();

        document.GetElementById("a")!.SetAttribute("style", "width:700px");
        Width(Relayout(document, sheet), "k").Should().Be(10, "the container is 100px wide again");
    }

    [TestMethod]
    public void Class_write_before_an_aborted_layout_restyles_the_sibling_in_the_next_layout()
    {
        var sheet = CssParser.ParseStyleSheet(
            ".s { width: 10px; height: 1px; } .on + .s { width: 50px; } #t { font-size: 30px; }");
        var document = Parse("<div id=a></div><div id=s class=s></div><div id=t>x</div>");
        Width(Relayout(document, sheet), "s").Should().Be(10);

        document.GetElementById("a")!.SetAttribute("class", "on");
        FluentActions.Invoking(() => Relayout(document, sheet, new StopAtFontSize(30)))
            .Should().Throw<OperationCanceledException>();

        document.GetElementById("a")!.SetAttribute("style", "height:5px");
        Width(Relayout(document, sheet), "s").Should().Be(50);
    }

    [TestMethod]
    [Spec("css-contain-3", "https://www.w3.org/TR/css-contain-3/#container-lengths", section: "5.1")]
    public void Container_resize_restyles_a_cq_font_size()
    {
        var sheet = CssParser.ParseStyleSheet(".c { container-type: inline-size; } .f { font-size: 5cqw; } .k { width: 2em; height: 1px; }");
        var document = Parse("<div id=c class=c style=\"width:200px\"><div class=f><div id=k class=k></div></div></div>");
        Width(Relayout(document, sheet), "k").Should().Be(20);

        document.GetElementById("c")!.SetAttribute("style", "width:400px");
        Width(Relayout(document, sheet), "k").Should().Be(40);
    }

    [TestMethod]
    public void Media_context_changed_on_the_previous_engine_does_not_keep_its_styles()
    {
        var sheet = CssParser.ParseStyleSheet(
            "#s { width: 10px; height: 1px; } @media (min-width: 900px) { #s { width: 50px; } }");
        var document = Parse("<div id=s></div>");
        var wide = new StyleEngine(new CustomPropertyRegistry());
        wide.AddStyleSheet(sheet);
        wide.MediaContext = wide.MediaContext with { ViewportWidthPx = 1000 };
        Width(new LayoutEngine(wide).LayoutDocument(document, Viewport), "s").Should().Be(50);

        // A host that keeps the engine of the last layout moves it to the new
        // viewport before the next layout builds its own engine.
        wide.MediaContext = wide.MediaContext with { ViewportWidthPx = 800 };
        var narrow = new StyleEngine(new CustomPropertyRegistry());
        narrow.AddStyleSheet(sheet);
        narrow.MediaContext = narrow.MediaContext with { ViewportWidthPx = 800 };
        Width(new LayoutEngine(narrow).LayoutDocument(document, Viewport), "s").Should().Be(10);
    }

    private sealed class StopAtFontSize(double fontSize) : ITextMeasurer
    {
        private static readonly DefaultTextMeasurer Inner = DefaultTextMeasurer.Instance;

        public double MeasureWidth(string text, double size, FontSpec spec)
            => Inner.MeasureWidth(text, Checked(size), spec);

        public ShapedRun Shape(string text, double size, FontSpec spec)
            => Inner.Shape(text, Checked(size), spec);

        public double NormalLineHeight(double size, FontSpec spec)
            => Inner.NormalLineHeight(Checked(size), spec);

        public double Baseline(double size, FontSpec spec)
            => Inner.Baseline(Checked(size), spec);

        public double XHeight(double size, FontSpec spec)
            => Inner.XHeight(Checked(size), spec);

        public CharWidths? CharWidths(double size, FontSpec spec)
            => Inner.CharWidths(Checked(size), spec);

        private double Checked(double size)
            => size == fontSize ? throw new OperationCanceledException() : size;
    }
}
