using AwesomeAssertions;
using Starling.Common.Image;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Html;
using Starling.Layout.Tree;
using Starling.Spec;
using Starling.Url;
using Starling.Css.PropertiesValues;

namespace Starling.Engine.Tests;

/// <summary>
/// Inline <c>&lt;svg&gt;</c> rendering: the fetcher serializes a parsed SVG
/// subtree and rasterizes it through the managed decoder, resolving
/// <c>currentColor</c> against the element's computed color. This is what makes
/// inline icons (e.g. the netclaw "Search docs" magnifying glass) draw instead
/// of vanishing.
/// </summary>
[TestClass]
public sealed class InlineSvgFetcherTests
{
    private static Element FirstSvg(string html)
        => HtmlParser.Parse(html).GetElementsByTagName("svg").First();

    private static Func<Element, ComputedStyle> StylesOf(string css)
    {
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return engine.Compute;
    }

    private static DecodedImage Raster(ResolvedImage image) => image.Source.PixelsAtConcreteSize(300, 150);

    private static (byte R, byte G, byte B, byte A) Pixel(ResolvedImage image, int x, int y)
    {
        var raster = Raster(image);
        var px = raster.Pixels.Span;
        var i = (y * raster.Width + x) * 4;
        return (px[i], px[i + 1], px[i + 2], px[i + 3]);
    }

    [TestMethod]
    public void Serializer_round_trips_tags_attributes_and_escaping()
    {
        var svg = FirstSvg(
            """<body><svg viewBox="0 0 24 24" stroke="currentColor"><circle cx="11" cy="11" r="8"></circle><path d="m21 21-4.35-4.35"></path></svg></body>""");

        var xml = InlineSvgSerializer.Serialize(svg, StylesOf(string.Empty));

        xml.Should().StartWith("<svg");
        xml.Should().Contain("viewBox=\"0 0 24 24\"").And.Contain("stroke=\"currentColor\"");
        xml.Should().Contain("<circle").And.Contain("cx=\"11\"").And.Contain("r=\"8\"");
        xml.Should().Contain("<path").And.Contain("d=\"m21 21-4.35-4.35\"");
        // Well-formed enough for the decoder's XML parser to consume.
        var act = () => System.Xml.Linq.XDocument.Parse(xml);
        act.Should().NotThrow();
    }

    [TestMethod]
    public void Inline_svg_resolves_to_a_raster_in_currentColor()
    {
        var svg = FirstSvg(
            """<body><svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><circle cx="12" cy="12" r="8"></circle></svg></body>""");

        using var fetcher = new ImageFetcher(
            NullLoggerFactory.Instance,
            () => throw new InvalidOperationException("inline svg must not hit the network"), TestFetchClients.Create(UrlParser.Parse("about:blank").Value, Origin.NewOpaque()), ImageLoadLimits.Default);

        var ok = fetcher.TryResolveInlineSvg(svg, StylesOf("svg { color: rgb(0, 128, 255) }"), out var resolved);

        ok.Should().BeTrue();
        resolved.Natural.Should().Be(NaturalSize.Of(24, 24));

        // A stroke ring is painted in the supplied blue (currentColor), and the
        // disc center stays transparent (fill="none").
        var raster = Raster(resolved);
        var px = raster.Pixels.Span;
        int blue = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] > 0 && px[i + 2] > 150 && px[i] < 80)
            {
                blue++;
            }
        }

        blue.Should().BeGreaterThan(0);

        int center = (12 * raster.Width + 12) * 4;
        px[center + 3].Should().Be(0);
    }

    [TestMethod]
    public void Inline_svg_decode_is_cached_per_element()
    {
        var svg = FirstSvg(
            """<body><svg width="16" height="16" viewBox="0 0 16 16"><rect width="16" height="16" fill="red"></rect></svg></body>""");

        using var fetcher = new ImageFetcher(NullLoggerFactory.Instance, () => throw new InvalidOperationException(), TestFetchClients.Create(UrlParser.Parse("about:blank").Value, Origin.NewOpaque()), ImageLoadLimits.Default);

        var styles = StylesOf(string.Empty);
        fetcher.TryResolveInlineSvg(svg, styles, out var a).Should().BeTrue();
        fetcher.TryResolveInlineSvg(svg, styles, out var b).Should().BeTrue();
        ReferenceEquals(a.Source, b.Source).Should().BeTrue("a second resolve returns the cached raster");
    }

    [TestMethod]
    [Spec("svg2", "https://www.w3.org/TR/SVG2/painting.html#SpecifyingFillPaint", section: "13.2")]
    public void Inline_svg_paints_fill_set_by_a_document_style_sheet()
    {
        var svg = FirstSvg(
            """<body><svg width="40" height="10" viewBox="0 0 40 10"><path class="p" d="M0 0h10v10H0z"></path><path class="p" d="M20 0h10v10H20z"></path></svg></body>""");
        var styles = StylesOf(":root { --purple: #b870ff } .p:first-child { fill: var(--purple) } .p:nth-child(2) { fill: rgb(251, 143, 68) }");

        using var fetcher = new ImageFetcher(NullLoggerFactory.Instance, () => throw new InvalidOperationException(), TestFetchClients.Create(UrlParser.Parse("about:blank").Value, Origin.NewOpaque()), ImageLoadLimits.Default);
        fetcher.TryResolveInlineSvg(svg, styles, out var image).Should().BeTrue();

        Pixel(image, 5, 5).Should().Be(((byte)184, (byte)112, (byte)255, (byte)255));
        Pixel(image, 25, 5).Should().Be(((byte)251, (byte)143, (byte)68, (byte)255));
    }

    [TestMethod]
    [Spec("css-transforms-1", "https://www.w3.org/TR/css-transforms-1/#transform-attribute-specificity")]
    public void Inline_svg_applies_a_transform_from_a_document_style_sheet_over_the_attribute()
    {
        var svg = FirstSvg(
            """<body><svg width="20" height="20" viewBox="0 0 20 20"><rect class="r" width="4" height="4" fill="red" transform="translate(2 2)"></rect></svg></body>""");
        var styles = StylesOf(".r { transform: translate(10px, 10px) rotate(0.25turn) }");

        using var fetcher = new ImageFetcher(NullLoggerFactory.Instance, () => throw new InvalidOperationException(), TestFetchClients.Create(UrlParser.Parse("about:blank").Value, Origin.NewOpaque()), ImageLoadLimits.Default);
        fetcher.TryResolveInlineSvg(svg, styles, out var image).Should().BeTrue();

        // rotate(90deg) about the SVG origin maps the rect to x -4..0, then the
        // translation moves it to x 6..10, y 10..14.
        Pixel(image, 8, 12).R.Should().Be(255, "the style sheet transform applies");
        Pixel(image, 3, 3).A.Should().Be(0, "the transform attribute is overridden");
    }

    [TestMethod]
    [Spec("css-transforms-1", "https://www.w3.org/TR/css-transforms-1/#transform-attribute-specificity")]
    [DataRow(".r { transform: none }", 3, 3, 13, 13)]
    [DataRow(".r { fill: red }", 13, 13, 3, 3)]
    public void Inline_svg_transform_attribute_yields_to_any_style_sheet_transform(string css, int paintedX, int paintedY, int emptyX, int emptyY)
    {
        var svg = FirstSvg(
            """<body><svg width="20" height="20" viewBox="0 0 20 20"><rect class="r" width="6" height="6" fill="red" transform="translate(10, 10)"></rect></svg></body>""");
        var styles = StylesOf(css);

        using var fetcher = new ImageFetcher(NullLoggerFactory.Instance, () => throw new InvalidOperationException(), TestFetchClients.Create(UrlParser.Parse("about:blank").Value, Origin.NewOpaque()), ImageLoadLimits.Default);
        fetcher.TryResolveInlineSvg(svg, styles, out var image).Should().BeTrue();

        Pixel(image, paintedX, paintedY).R.Should().Be(255);
        Pixel(image, emptyX, emptyY).A.Should().Be(0);
    }

    [TestMethod]
    [Spec("svg2", "https://www.w3.org/TR/SVG2/styling.html#PresentationAttributes", section: "6.6")]
    public void Inline_svg_resolves_var_in_presentation_attributes()
    {
        var svg = FirstSvg(
            """
            <body><svg width="80" height="40" viewBox="0 0 8 4" preserveAspectRatio="none">
              <defs><linearGradient id="g" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="var(--canvas)" stop-opacity="1"></stop><stop offset="1" stop-color="var(--canvas)" stop-opacity="0"></stop></linearGradient></defs>
              <rect fill="var(--canvas)" width="8" height="4"></rect>
              <rect fill="url(#g)" width="8" height="4"></rect>
              <path class="grid" d="M 4 0 V 4" stroke="var(--border)"></path>
            </svg></body>
            """);
        var styles = StylesOf(":root { --canvas: #f2f5f3; --border: #d1d9e0 } .grid { fill: none; stroke-width: .5px }");

        using var fetcher = new ImageFetcher(NullLoggerFactory.Instance, () => throw new InvalidOperationException(), TestFetchClients.Create(UrlParser.Parse("about:blank").Value, Origin.NewOpaque()), ImageLoadLimits.Default);
        fetcher.TryResolveInlineSvg(svg, styles, out var image).Should().BeTrue();

        ShouldBeNear(Pixel(image, 10, 10), (242, 245, 243), "the canvas rect and the gradient over it share one color");
        ShouldBeNear(Pixel(image, 40, 30), (209, 217, 224), "the line is 5px wide around x=40");
        ShouldBeNear(Pixel(image, 34, 30), (242, 245, 243), "the .grid stroke-width is .5 user units, not 1");
    }

    private static void ShouldBeNear((byte R, byte G, byte B, byte A) actual, (int R, int G, int B) expected, string because)
    {
        actual.A.Should().Be(255, because);
        new[] { actual.R - expected.R, actual.G - expected.G, actual.B - expected.B }
            .Should().AllSatisfy(d => Math.Abs(d).Should().BeLessThanOrEqualTo(2), because);
    }
}
