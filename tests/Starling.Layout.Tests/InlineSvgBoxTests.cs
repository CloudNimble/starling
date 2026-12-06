using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Layout.Text;
using Starling.Layout.Tree;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests;

/// <summary>
/// An inline <c>&lt;svg&gt;</c> is built as a replaced <see cref="ImageBox"/>
/// when the image resolver can rasterize it (so it is sized by the same CSS
/// width/height path as <c>&lt;img&gt;</c>), and degrades to the element's
/// accessible name when it cannot.
/// </summary>
[TestClass]
public sealed class InlineSvgBoxTests
{
    /// <summary>Resolver that hands back a fixed 24×24 raster for any inline svg.</summary>
    private sealed class FakeSvgResolver : IImageResolver
    {
        public bool TryResolveUrl(string url, out ImageSource image)
        {
            image = null!;
            return false;
        }

        public CssColor? LastCurrentColor;
        public bool TryResolve(Element element, out ResolvedImage image) { image = default; return false; }
        public bool TryResolveInlineSvg(Element svg, Func<Element, ComputedStyle> styleOf, out ResolvedImage image)
        {
            LastCurrentColor = styleOf(svg).GetColor(PropertyId.Color);
            var decoded = DecodedImage.FromBuffer(24, 24, new byte[24 * 24 * 4]);
            image = new ResolvedImage(NaturalSize.Of(24, 24), decoded);
            return true;
        }
    }

    private static BlockBox Layout(string html, IImageResolver images, Size viewport)
        => new LayoutEngine(new StyleEngine(new CustomPropertyRegistry()), DefaultTextMeasurer.Instance, images)
            .LayoutDocument(HtmlParser.Parse(html), viewport);

    private static T? Find<T>(Box.Box box) where T : Box.Box
    {
        if (box is T t)
        {
            return t;
        }

        foreach (var c in box.Children)
        {
            if (Find<T>(c) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    [TestMethod]
    public void Inline_svg_becomes_an_image_box_sized_by_css()
    {
        var resolver = new FakeSvgResolver();
        var root = Layout(
            """<body><a style="color:#8a8fa3"><svg viewBox="0 0 24 24" style="width:16px;height:16px"></svg>x</a></body>""",
            resolver, new Size(400, 300));

        var img = Find<ImageBox>(root);
        img.Should().NotBeNull();
        // CSS width/height win over the 24×24 intrinsic raster.
        img!.Frame.Width.Should().BeApproximately(16, 0.5);
        img.Frame.Height.Should().BeApproximately(16, 0.5);
        // currentColor was taken from the (inherited) computed color.
        resolver.LastCurrentColor.Should().NotBeNull();
        (resolver.LastCurrentColor!.R, resolver.LastCurrentColor.G, resolver.LastCurrentColor.B)
            .Should().Be(((byte)0x8a, (byte)0x8f, (byte)0xa3));
    }

    [SpecFact]
    [Spec("css2", "https://www.w3.org/TR/CSS22/visuren.html#inline-formatting", section: "9.4.2")]
    public void Inline_svg_margin_border_and_padding_take_inline_space()
    {
        var root = Layout(
            """
            <body style="margin:0;font:16px/20px sans-serif">
            <div>A<svg width="16" height="16" style="margin:0 8px"></svg>B</div>
            <div>A<svg width="16" height="16" style="padding:0 4px;border:2px solid"></svg>B</div>
            </body>
            """,
            new FakeSvgResolver(), new Size(400, 300));

        var rows = FindAll<ImageBox>(root);
        var texts = FindAll<TextBox>(root).Where(t => t.Text.Trim().Length > 0).ToList();
        var marginA = texts[0].Fragments[0];
        var marginB = texts[1].Fragments[0];
        rows[0].Frame.X.Should().BeApproximately(marginA.X + marginA.Width + 8, 0.01, "the left margin separates A from the svg");
        rows[0].Frame.Width.Should().Be(16);
        marginB.X.Should().BeApproximately(rows[0].Frame.X + 16 + 8, 0.01, "the right margin separates the svg from B");

        var paddedA = texts[2].Fragments[0];
        var paddedB = texts[3].Fragments[0];
        rows[1].Frame.X.Should().BeApproximately(paddedA.X + paddedA.Width, 0.01);
        rows[1].Frame.Width.Should().Be(16 + (2 * 4) + (2 * 2), "the frame is the border box");
        rows[1].Border.Left.Should().Be(2);
        rows[1].Padding.Left.Should().Be(4);
        paddedB.X.Should().BeApproximately(rows[1].Frame.X + 28, 0.01);
    }

    [SpecFact]
    [Spec("css2", "https://www.w3.org/TR/CSS22/visudet.html#line-height", section: "10.8.1")]
    public void Inline_svg_vertical_margins_add_to_the_line_box_height()
    {
        var root = Layout(
            """
            <body style="margin:0;font:16px/20px sans-serif">
            <div>A<svg width="40" height="40"></svg></div>
            <div>A<svg width="40" height="40" style="margin:10px 0"></svg></div>
            </body>
            """,
            new FakeSvgResolver(), new Size(400, 300));

        var blocks = FindAll<BlockBox>(root).Where(b => b.Element?.LocalName == "div").ToList();
        var images = FindAll<ImageBox>(root);
        blocks[1].Frame.Height.Should().BeApproximately(blocks[0].Frame.Height + 20, 0.01,
            "the replaced box's margin box sits on the baseline");
        images[1].Frame.Y.Should().BeApproximately(images[0].Frame.Y + 10, 0.01, "the frame is the border box, below the top margin");
    }

    private static List<T> FindAll<T>(Box.Box box) where T : Box.Box
    {
        var found = new List<T>();
        Collect(box);
        return found;

        void Collect(Box.Box current)
        {
            if (current is T t)
            {
                found.Add(t);
            }

            foreach (var child in current.Children)
            {
                Collect(child);
            }
        }
    }

    [TestMethod]
    public void Inline_svg_falls_back_to_accessible_name_when_unrenderable()
    {
        // NullImageResolver never resolves → degrade to aria-label text.
        var root = Layout(
            """<body><span><svg aria-label="Menu" viewBox="0 0 24 24"></svg></span></body>""",
            NullImageResolver.Instance, new Size(400, 300));

        Find<ImageBox>(root).Should().BeNull();
        var text = Find<TextBox>(root);
        text.Should().NotBeNull();
        text!.Text.Should().Be("Menu");
    }
}
