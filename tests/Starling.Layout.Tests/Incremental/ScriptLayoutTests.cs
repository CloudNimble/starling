// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Css.Cascade;
using Starling.Css.Media;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Layout.Incremental;
using Starling.Layout.Text;
using Starling.Layout.Tree;
using Starling.Layout.Verification;
using Starling.Spec;

namespace Starling.Layout.Tests.Incremental;

/// <summary>
/// Script reads lay the document out again after each batch of writes. Each
/// layout must give what a layout of the current document from scratch gives.
/// </summary>
[TestClass]
public sealed class ScriptLayoutTests
{
    private static readonly Size Viewport = new(800, 600);

    private static StyleEngine Engine(StyleSheet sheet)
    {
        var style = new StyleEngine
        {
            MediaContext = new MediaContext(ViewportWidthPx: Viewport.Width, ViewportHeightPx: Viewport.Height),
        };
        style.AddStyleSheet(sheet);
        return style;
    }

    private static BlockBox FromScratch(
        Document document, StyleSheet sheet, ITextMeasurer? measurer = null, IImageResolver? images = null)
        => new LayoutEngine(Engine(sheet), measurer, images).LayoutDocument(document, Viewport);

    private static BlockBox ForScript(LayoutSession session, Document document, ITextMeasurer? measurer = null)
        => session.LayoutForScript(document, Viewport, measurer ?? DefaultTextMeasurer.Instance, CancellationToken.None);

    private static Document Parse(string body) => HtmlParser.Parse($"<body style=\"margin:0\">{body}</body>");

    private static Box.Box Find(Box.Box box, string id)
        => FindOrNull(box, id) ?? throw new AssertFailedException($"no box for #{id}");

    private static Box.Box? FindOrNull(Box.Box box, string id)
    {
        if (box.Element?.GetAttribute("id") == id)
        {
            return box;
        }

        foreach (var child in box.Children)
        {
            if (FindOrNull(child, id) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    [TestMethod]
    [DataRow("<div id=t style=\"height:10px\"></div><div>after</div>", "height:30px", DisplayName = "block height moves later siblings")]
    [DataRow("<div id=t style=\"font-size:10px\"><p>some text that wraps when it grows</p></div>", "font-size:40px", DisplayName = "font size reaches inherited text")]
    [DataRow("<div style=\"display:flex\"><div id=t style=\"width:10px\">a</div><div style=\"flex:1\">b</div></div>", "width:100px", DisplayName = "flex item resizes its sibling")]
    [DataRow("<div style=\"display:grid;grid-template-columns:auto 1fr\"><div id=t style=\"width:10px\">a</div><div>b</div></div>", "width:200px", DisplayName = "grid item resizes its track")]
    [DataRow("<div id=t style=\"float:left;width:50px;height:50px\"></div><p>text beside the float wraps around it</p>", "float:left;width:300px;height:80px", DisplayName = "float pushes text")]
    [DataRow("<div id=t style=\"display:none\">x</div><div>after</div>", "display:block", DisplayName = "hidden element appears")]
    [DataRow("<div id=t>x</div><div>after</div>", "display:none", DisplayName = "element disappears")]
    [DataRow("<div id=t>x</div><div>after</div>", "display:inline", DisplayName = "block becomes inline")]
    [DataRow("<div style=\"position:relative;height:100px\"><div id=t style=\"height:20px\"></div><div>after</div></div>", "position:absolute;top:30px;height:20px", DisplayName = "element leaves the flow")]
    [DataRow("<p>aa <span id=t style=\"font-size:10px\">bb</span> cc</p><div>after</div>", "font-size:30px", DisplayName = "inline span grows its line")]
    [DataRow("<div id=t style=\"position:relative;height:50px\"><div style=\"position:absolute;bottom:0;height:10px;width:10px\"></div></div>", "position:relative;height:150px", DisplayName = "absolute child follows its container")]
    [DataRow("<div id=t style=\"opacity:0\">x</div>", "opacity:1;transform:translateY(20px)", DisplayName = "paint-only write")]
    public void Inline_style_write_matches_a_layout_from_scratch(string body, string written)
    {
        var sheet = CssParser.ParseStyleSheet("");
        var document = Parse(body);
        var session = new LayoutSession(Engine(sheet));
        ForScript(session, document);

        document.GetElementById("t")!.SetAttribute("style", written);
        var relaid = ForScript(session, document);

        LayoutVerifier.FindFirstDivergence(relaid, FromScratch(document, sheet)).Should().BeNull();
    }

    [TestMethod]
    public void Writes_to_an_element_and_its_descendant_match_a_layout_from_scratch()
    {
        var sheet = CssParser.ParseStyleSheet("");
        var document = Parse("<div id=a style=\"font-size:10px\"><div id=b style=\"width:10em;height:1em\"></div></div><div>after</div>");
        var session = new LayoutSession(Engine(sheet));
        ForScript(session, document);

        document.GetElementById("b")!.SetAttribute("style", "width:20em;height:2em");
        document.GetElementById("a")!.SetAttribute("style", "font-size:20px");
        var relaid = ForScript(session, document);

        Find(relaid, "b").Frame.Width.Should().Be(400);
        LayoutVerifier.FindFirstDivergence(relaid, FromScratch(document, sheet)).Should().BeNull();
    }

    [TestMethod]
    public void Inline_style_write_that_resizes_a_container_restyles_what_reads_it()
    {
        var sheet = CssParser.ParseStyleSheet(".c { container-type: inline-size; } .k { width: 50cqw; height: 1px; margin-left: 5cqw; }");
        var document = Parse("<div id=c class=c style=\"width:200px\"><div id=k class=k></div></div>");
        var session = new LayoutSession(Engine(sheet));
        Find(ForScript(session, document), "k").Frame.Width.Should().Be(100);

        document.GetElementById("c")!.SetAttribute("style", "width:400px");
        var relaid = ForScript(session, document);

        Find(relaid, "k").Frame.Width.Should().Be(200);
        session.Style.Compute(document.GetElementById("k")!, context: null).Get(PropertyId.MarginLeft)
            .Should().Be(new CssLength(20, CssLengthUnit.Px), "a script reads computed style from the session's engine");
        LayoutVerifier.FindFirstDivergence(relaid, FromScratch(document, sheet)).Should().BeNull();
    }

    [TestMethod]
    [Spec("css-contain-3", "https://www.w3.org/TR/css-contain-3/#container-lengths", section: "5.1")]
    public void Inline_style_write_that_resizes_a_container_restyles_a_cq_font_size()
    {
        var sheet = CssParser.ParseStyleSheet(".c { container-type: inline-size; } .f { font-size: 5cqw; } .k { width: 2em; height: 1px; }");
        var document = Parse("<div id=c class=c style=\"width:200px\"><div class=f><div id=k class=k></div></div></div>");
        var session = new LayoutSession(Engine(sheet));
        Find(ForScript(session, document), "k").Frame.Width.Should().Be(20);

        document.GetElementById("c")!.SetAttribute("style", "width:400px");
        var relaid = ForScript(session, document);

        Find(relaid, "k").Frame.Width.Should().Be(40);
        LayoutVerifier.FindFirstDivergence(relaid, FromScratch(document, sheet)).Should().BeNull();
    }

    [TestMethod]
    public void Inline_style_write_that_creates_the_first_container_restyles_what_reads_it()
    {
        var sheet = CssParser.ParseStyleSheet(".k { width: 50cqw; height: 1px; }");
        var document = Parse("<div id=c style=\"width:300px\"><div id=k class=k></div></div>");
        var session = new LayoutSession(Engine(sheet));
        Find(ForScript(session, document), "k").Frame.Width.Should().Be(400, "without a container cqw uses the viewport");

        document.GetElementById("c")!.SetAttribute("style", "width:300px;container-type:inline-size");
        var relaid = ForScript(session, document);

        Find(relaid, "k").Frame.Width.Should().Be(150);
    }

    [TestMethod]
    public void Container_sizes_set_by_another_layout_with_the_engine_are_not_reused()
    {
        var sheet = CssParser.ParseStyleSheet(".c { width: 50%; container-type: inline-size; } .k { width: 50cqw; height: 1px; }");
        var document = Parse("<div id=c class=c><div id=k class=k></div></div>");
        var session = new LayoutSession(Engine(sheet));
        Find(ForScript(session, document), "k").Frame.Width.Should().Be(200);
        new LayoutEngine(session.Style).LayoutDocument(document, new Size(400, 600), nowMs: 0);

        document.GetElementById("k")!.SetAttribute("style", "height:2px");
        var relaid = ForScript(session, document);

        Find(relaid, "k").Frame.Width.Should().Be(200);
    }

    [TestMethod]
    public void Layout_after_an_aborted_layout_matches_a_layout_from_scratch()
    {
        var sheet = CssParser.ParseStyleSheet(".s { width: 10px; height: 1px; } .on + .s { width: 50px; }");
        var document = Parse("<div id=a></div><div id=s class=s></div><div id=b style=\"height:5px\"></div>");
        var session = new LayoutSession(Engine(sheet));
        ForScript(session, document);

        document.GetElementById("a")!.SetAttribute("class", "on");
        var act = () => session.LayoutForScript(document, Viewport, DefaultTextMeasurer.Instance, new CancellationToken(canceled: true));
        act.Should().Throw<OperationCanceledException>();
        var relaid = ForScript(session, document);

        Find(relaid, "s").Frame.Width.Should().Be(50);
        LayoutVerifier.FindFirstDivergence(relaid, FromScratch(document, sheet)).Should().BeNull();
    }

    [TestMethod]
    public void Class_write_restyles_the_following_sibling()
    {
        var sheet = CssParser.ParseStyleSheet(".s { width: 10px; height: 1px; } .on + .s { width: 50px; }");
        var document = Parse("<div id=a></div><div id=s class=s></div>");
        var session = new LayoutSession(Engine(sheet));
        ForScript(session, document);

        document.GetElementById("a")!.SetAttribute("style", "height:5px");
        document.GetElementById("a")!.SetAttribute("class", "on");
        var relaid = ForScript(session, document);

        Find(relaid, "s").Frame.Width.Should().Be(50);
    }

    [TestMethod]
    public void Inline_style_write_reaches_a_sibling_selected_on_the_style_attribute()
    {
        var sheet = CssParser.ParseStyleSheet(".s { width: 10px; height: 1px; } [style*=\"wide\"] + .s { width: 50px; }");
        var document = Parse("<div id=a style=\"--x:narrow\"></div><div id=s class=s></div>");
        var session = new LayoutSession(Engine(sheet));
        ForScript(session, document);

        document.GetElementById("a")!.SetAttribute("style", "--x:wide");
        var relaid = ForScript(session, document);

        Find(relaid, "s").Frame.Width.Should().Be(50);
    }

    [TestMethod]
    public void Inserted_element_is_laid_out()
    {
        var sheet = CssParser.ParseStyleSheet("");
        var document = Parse("<div id=p><div style=\"height:10px\"></div></div><div id=after></div>");
        var session = new LayoutSession(Engine(sheet));
        ForScript(session, document);

        var added = document.CreateElement("div");
        added.SetAttribute("style", "height:25px");
        document.GetElementById("p")!.AppendChild(added);
        var relaid = ForScript(session, document);

        Find(relaid, "after").Frame.Y.Should().Be(35);
    }

    [TestMethod]
    public void Engine_changed_in_place_restyles_without_a_document_write()
    {
        var sheet = CssParser.ParseStyleSheet(".s { width: 10px; height: 1px; } @media (prefers-color-scheme: dark) { .s { width: 50px; } }");
        var document = Parse("<div id=s class=s></div>");
        var session = new LayoutSession(Engine(sheet));
        Find(ForScript(session, document), "s").Frame.Width.Should().Be(10);

        session.Style.MediaContext = session.Style.MediaContext with { ColorScheme = ColorScheme.Dark };
        var relaid = ForScript(session, document);

        Find(relaid, "s").Frame.Width.Should().Be(50);
    }

    [TestMethod]
    public void Image_that_loads_between_layouts_takes_its_size()
    {
        var sheet = CssParser.ParseStyleSheet("");
        var document = Parse("<img id=i><div id=after></div>");
        var images = new LoadingImageResolver();
        var session = new LayoutSession(Engine(sheet), images);
        ForScript(session, document);

        images.Load(120, 40);
        document.GetElementById("after")!.SetAttribute("style", "height:5px");
        var relaid = ForScript(session, document);

        Find(relaid, "i").Frame.Width.Should().Be(120);
        LayoutVerifier.FindFirstDivergence(relaid, FromScratch(document, sheet, images: images)).Should().BeNull();
    }

    [TestMethod]
    public void New_measurer_measures_the_text_again()
    {
        var sheet = CssParser.ParseStyleSheet("");
        var document = Parse("<p id=p>text</p>");
        var session = new LayoutSession(Engine(sheet));
        ForScript(session, document);

        var tall = new TallLineMeasurer();
        var relaid = ForScript(session, document, tall);

        Find(relaid, "p").Frame.Height.Should().Be(Find(FromScratch(document, sheet, tall), "p").Frame.Height);
    }

    [TestMethod]
    public void Write_drained_by_another_layout_still_restyles()
    {
        var sheet = CssParser.ParseStyleSheet(".c { width: 10em; height: 1px; }");
        var document = Parse("<div id=p style=\"font-size:10px\"><div id=c class=c></div></div>");
        var session = new LayoutSession(Engine(sheet));
        ForScript(session, document);

        document.GetElementById("p")!.SetAttribute("style", "font-size:20px");
        Find(FromScratch(document, sheet), "c").Frame.Width.Should().Be(200);
        var relaid = ForScript(session, document);

        Find(relaid, "c").Frame.Width.Should().Be(200);
    }

    [TestMethod]
    public void Layout_after_a_script_layout_drained_the_writes_restyles()
    {
        var sheet = CssParser.ParseStyleSheet(".c { width: 10em; height: 1px; }");
        var document = Parse("<div id=p style=\"font-size:10px\"><div id=c class=c></div></div>");
        var session = new LayoutSession(Engine(sheet));
        Find(FromScratch(document, sheet), "c").Frame.Width.Should().Be(100);
        Find(FromScratch(document, sheet), "c").Frame.Width.Should().Be(100);
        ForScript(session, document);

        document.GetElementById("p")!.SetAttribute("style", "font-size:20px");
        ForScript(session, document);

        Find(FromScratch(document, sheet), "c").Frame.Width.Should().Be(200);
    }

    [TestMethod]
    public void Max_content_probe_of_a_nested_flex_item_leaves_no_frames_behind()
    {
        var sheet = CssParser.ParseStyleSheet("""
            .root { display: flex; flex-direction: column; }
            .groups { display: flex; width: 1248px; margin: 0; padding: 0; }
            .column { display: flex; flex-direction: column; margin: 0; padding: 0; }
            .link { display: flex; width: calc(min(100% + 24px, 480px)); }
            .icon { width: 24px; height: 24px; flex-shrink: 0; }
            """);
        var document = Parse("""
            <div class=root><ul class=groups>
            <li><div class=column><ul class=column><li><a id=a1 class=link><span class=icon></span><span class=column><span>Title</span><span>Repository hosting, code review, and collaboration</span></span></a></li></ul></div></li>
            <li><div class=column><ul class=column><li><a id=a2 class=link><span class=icon></span><span class=column><span>Title</span><span>Automate any workflow</span></span></a></li></ul></div></li>
            </ul><div id=t style="height:10px"></div></div>
            """);
        var session = new LayoutSession(Engine(sheet));
        var first = ForScript(session, document);
        Find(first, "a1").Frame.Width.Should().BeLessThanOrEqualTo(480);
        Find(first, "a2").Frame.Width.Should().BeLessThanOrEqualTo(480);
        LayoutVerifier.FindFirstDivergence(first, FromScratch(document, sheet)).Should().BeNull();

        document.GetElementById("t")!.SetAttribute("style", "height:20px");
        var relaid = ForScript(session, document);

        LayoutVerifier.FindFirstDivergence(relaid, FromScratch(document, sheet)).Should().BeNull();
    }

    [TestMethod]
    public void Absolutely_positioned_child_does_not_widen_a_grid_item_on_relayout()
    {
        var sheet = CssParser.ParseStyleSheet("""
            .cell { display: grid; width: 170px; }
            .tile { grid-area: 1 / 1; }
            .panel { grid-area: 1 / 1; display: grid; position: relative; min-width: 0; }
            .panel::before { content: ""; position: absolute; top: 0; left: 0; right: -1px; bottom: -1px; }
            .name { margin: 0; white-space: nowrap; }
            """);
        var document = Parse("<div class=cell><div id=t class=tile></div><a id=p class=panel><p class=name>a repository name wider than its cell</p></a></div>");
        var session = new LayoutSession(Engine(sheet));
        var width = Find(ForScript(session, document), "p").Frame.Width;

        for (var i = 1; i <= 3; i++)
        {
            document.GetElementById("t")!.SetAttribute("style", $"--opacity: 0.{i}");
            var relaid = ForScript(session, document);

            Find(relaid, "p").Frame.Width.Should().Be(width, "an absolutely positioned box adds nothing to its container's max-content width");
            LayoutVerifier.FindFirstDivergence(relaid, FromScratch(document, sheet)).Should().BeNull();
        }
    }

    private sealed class LoadingImageResolver : IImageResolver
    {
        private readonly DecodedImage _image = DecodedImage.CreatePooled(1, 1, span => span.Fill(0xff));
        private (double Width, double Height)? _size;

        public int Version { get; private set; }

        public void Load(double width, double height)
        {
            _size = (width, height);
            Version++;
        }

        public bool TryResolve(Element element, out ResolvedImage image)
        {
            if (_size is { } size)
            {
                image = new ResolvedImage(size.Width, size.Height, _image);
                return true;
            }

            image = default;
            return false;
        }
    }

    private sealed class TallLineMeasurer : ITextMeasurer
    {
        private readonly DefaultTextMeasurer _inner = DefaultTextMeasurer.Instance;

        public double MeasureWidth(string text, double fontSize, FontSpec spec) => _inner.MeasureWidth(text, fontSize, spec);

        public ShapedRun Shape(string text, double fontSize, FontSpec spec) => _inner.Shape(text, fontSize, spec);

        public double NormalLineHeight(double fontSize, FontSpec spec) => 3 * _inner.NormalLineHeight(fontSize, spec);

        public double Baseline(double fontSize, FontSpec spec) => _inner.Baseline(fontSize, spec);
    }
}
