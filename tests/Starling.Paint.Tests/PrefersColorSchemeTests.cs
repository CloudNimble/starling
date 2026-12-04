using AwesomeAssertions;
using Starling.Css.Media;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Css.Parser;
using Starling.Html;
using Starling.Spec;
namespace Starling.Paint.Tests;

/// <summary>
/// The Painter accepts a <see cref="ColorScheme"/> and threads it into the
/// <c>StyleEngine.MediaContext</c> so author <c>@media (prefers-color-scheme:
/// …)</c> rules participate in the cascade. The interactive shell binds this
/// to its light/dark theme button.
/// </summary>
[TestClass]
public sealed class PrefersColorSchemeTests
{
    private const string Html =
        "<html><head><style>" +
        "  body { color: black; }" +
        "  @media (prefers-color-scheme: dark) { body { color: white; } }" +
        "</style></head><body>hi</body></html>";

    [TestMethod]
    public void Light_scheme_does_not_match_dark_media_rule()
    {
        var doc = HtmlParser.Parse(Html);
        var (_, style) = new Painter().LayoutDocumentWithStyle(
            doc, new Starling.Layout.Size(200, 100),
            defaultFontSize: 16f, colorScheme: ColorScheme.Light);

        style.Compute(Body(doc)).GetColor(PropertyId.Color)
            .Should().Be(new CssColor(0, 0, 0));
    }

    [TestMethod]
    public void Dark_scheme_applies_dark_media_rule()
    {
        var doc = HtmlParser.Parse(Html);
        var (_, style) = new Painter().LayoutDocumentWithStyle(
            doc, new Starling.Layout.Size(200, 100),
            defaultFontSize: 16f, colorScheme: ColorScheme.Dark);

        style.Compute(Body(doc)).GetColor(PropertyId.Color)
            .Should().Be(new CssColor(255, 255, 255));
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/semantics.html#the-style-element", section: "4.2.6")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/semantics.html#attr-link-media", section: "4.2.4")]
    public void Media_attribute_of_a_style_or_link_element_conditions_its_sheet()
    {
        // Chrome: a 200px wide viewport ignores the (min-width:5000px) sheets
        // and applies the matching and the empty media sheets; at 6000px the
        // wide sheets apply.
        var doc = HtmlParser.Parse(
            "<html><head>" +
            "<style>body { color: black; width: 1px; height: 1px; margin-left: 1px }</style>" +
            "<style media='(min-width:5000px)'>body { color: red }</style>" +
            "<style media='screen and (max-width:5000px)'>body { width: 7px }</style>" +
            "<style media=''>body { height: 9px }</style>" +
            "<link rel=stylesheet href=wide.css media='(min-width:5000px)'>" +
            "</head><body>hi</body></html>");
        var linked = CssParser.ParseStyleSheet("body { margin-left: 30px }");
        var (_, style) = new Painter().LayoutDocumentWithStyle(
            doc, new Starling.Layout.Size(200, 100), externalStylesheet: _ => linked);

        var body = style.Compute(Body(doc));
        body.GetColor(PropertyId.Color).Should().Be(new CssColor(0, 0, 0));
        body.Get(PropertyId.Width).Should().Be(new CssLength(7, CssLengthUnit.Px));
        body.Get(PropertyId.Height).Should().Be(new CssLength(9, CssLengthUnit.Px));
        body.Get(PropertyId.MarginLeft).Should().Be(new CssLength(1, CssLengthUnit.Px));

        style.MediaContext = style.MediaContext with { ViewportWidthPx = 6000 };
        var wide = style.Compute(Body(doc));
        wide.GetColor(PropertyId.Color).Should().Be(new CssColor(255, 0, 0));
        wide.Get(PropertyId.MarginLeft).Should().Be(new CssLength(30, CssLengthUnit.Px));
    }

    private static Starling.Dom.Element Body(Starling.Dom.Document doc)
    {
        foreach (var b in doc.GetElementsByTagName("body"))
        {
            return b;
        }

        throw new InvalidOperationException("no <body>");
    }
}
