using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.CounterStyle;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Layout.Text;
using Starling.Layout.Tree;
using Starling.Css.WebAnimations;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests;

[TestClass]
[Spec("css-counter-styles-3", "https://www.w3.org/TR/css-counter-styles-3/")]
public sealed class ListMarkerTests
{
    [TestMethod]
    [DataRow("disc", MarkerSymbol.Disc)]
    [DataRow("circle", MarkerSymbol.Circle)]
    [DataRow("square", MarkerSymbol.Square)]
    public void Bullet_types_are_symbols(string type, MarkerSymbol expected)
        => ListMarker.Render(type, 1, CounterStyleResolver.Default).Should().Be(new MarkerContent.Symbol(expected));

    [TestMethod]
    public void None_renders_nothing()
        => ListMarker.Render("none", 3, CounterStyleResolver.Default).Should().BeNull();

    [TestMethod]
    [DataRow(1, "1. ")]
    [DataRow(42, "42. ")]
    public void Decimal_renders_number_with_dot(int ordinal, string expected)
        => Text("decimal", ordinal).Should().Be(expected);

    [TestMethod]
    [DataRow(1, "01. ")]
    [DataRow(9, "09. ")]
    [DataRow(10, "10. ")]
    public void Decimal_leading_zero_pads_to_two_digits(int ordinal, string expected)
        => Text("decimal-leading-zero", ordinal).Should().Be(expected);

    [TestMethod]
    [DataRow(1, "a. ")]
    [DataRow(26, "z. ")]
    [DataRow(27, "aa. ")]
    [DataRow(28, "ab. ")]
    public void Lower_alpha_is_bijective_base26(int ordinal, string expected)
        => Text("lower-alpha", ordinal).Should().Be(expected);

    [TestMethod]
    [DataRow(1, "A. ")]
    [DataRow(27, "AA. ")]
    public void Upper_alpha_is_bijective_base26(int ordinal, string expected)
        => Text("upper-alpha", ordinal).Should().Be(expected);

    [TestMethod]
    [DataRow(1, "i. ")]
    [DataRow(4, "iv. ")]
    [DataRow(9, "ix. ")]
    [DataRow(40, "xl. ")]
    [DataRow(1994, "mcmxciv. ")]
    public void Lower_roman_uses_subtractive_notation(int ordinal, string expected)
        => Text("lower-roman", ordinal).Should().Be(expected);

    [TestMethod]
    [DataRow(4, "IV. ")]
    [DataRow(2024, "MMXXIV. ")]
    public void Upper_roman_uses_subtractive_notation(int ordinal, string expected)
        => Text("upper-roman", ordinal).Should().Be(expected);

    [TestMethod]
    public void Roman_out_of_range_falls_back_to_decimal()
        => Text("upper-roman", 4000).Should().Be("4000. ");

    [TestMethod]
    public void Lower_alpha_zero_falls_back_to_decimal()
        => Text("lower-alpha", 0).Should().Be("0. ");

    [TestMethod]
    [Spec("css-counter-styles-3", "https://www.w3.org/TR/css-counter-styles-3/#typedef-counter-style-name", section: "1")]
    public void Undefined_type_renders_as_decimal()
        => Text("hebrew-undefined", 1).Should().Be("1. ");

    private static string? Text(string type, int ordinal)
        => (ListMarker.Render(type, ordinal, CounterStyleResolver.Default) as MarkerContent.Text)?.Value;

    // The issue #308 page: the item's content edge is at x=40.
    private const string ListPage = """
        <body style="margin:8px; font:16px/20px sans-serif">
        <ul style="margin:0; padding-left:32px; list-style-position:POSITION; list-style-type:TYPE"><li>text</li><li>more</li></ul>
        </body>
        """;

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#list-style-position-property", section: "3.2")]
    [DataRow("disc")]
    [DataRow("decimal")]
    public void Outside_marker_takes_no_inline_space(string type)
    {
        var root = LayoutList("outside", type);

        TextStartX(root, "text").Should().BeApproximately(40, 0.01);
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#list-style-position-property", section: "3.2")]
    public void Inside_symbol_marker_leads_the_first_line_by_its_width_and_a_1em_gap()
    {
        // The default measurer's 12.8px ascent gives a 6px disc box placed 1px
        // before the content edge, then a 16px gap.
        var root = LayoutList("inside", "disc");

        TextStartX(root, "text").Should().BeApproximately(61, 0.01);
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#list-style-position-property", section: "3.2")]
    public void Inside_text_marker_leads_the_first_line_by_its_text()
    {
        var root = LayoutList("inside", "decimal");

        var markerWidth = DefaultTextMeasurer.Instance.MeasureWidth("1. ", 16, FontSpec.FromStyle(null));
        TextStartX(root, "text").Should().BeApproximately(40 + markerWidth, 0.01);
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#list-style-position-property", section: "3.2")]
    public void Inside_marker_is_inline_content_that_text_align_moves()
    {
        var root = LayoutList("inside", "disc; text-align:center");

        var markerX = MarkerStartX(root);
        var textX = TextStartX(root, "text");
        markerX.Should().BeGreaterThan(300, "the marker is centred with the line");
        textX.Should().BeApproximately(markerX + 4 + 1 + 16, 0.01, "the 4px disc, its 1px side and a 1em gap lead the text");
    }

    [TestMethod]
    [Spec("css-lists-3", "https://www.w3.org/TR/css-lists-3/#list-style-position-property", section: "3.2")]
    public void Inside_marker_follows_text_indent()
    {
        var root = LayoutList("inside", "disc; text-indent:10px");

        MarkerStartX(root).Should().BeApproximately(50, 0.01);
    }

    [TestMethod]
    [Spec("css-pseudo-4", "https://www.w3.org/TR/css-pseudo-4/#marker-pseudo", section: "3.2")]
    public void Marker_animations_run_for_allowed_properties_only()
    {
        var style = new StyleEngine(new CustomPropertyRegistry());
        var engine = new LayoutEngine(style);
        var document = HtmlParser.Parse("<body><ul><li>a</li></ul></body>");
        var item = document.GetElementsByTagName("li")[0];
        var keyframes = KeyframeList.Create(
            [
                new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("color", "rgb(0, 0, 0)"), KeyframeProperty.Parse("font-size", "10px"), KeyframeProperty.Parse("padding-left", "0px")]),
                new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("color", "rgb(0, 0, 200)"), KeyframeProperty.Parse("font-size", "30px"), KeyframeProperty.Parse("padding-left", "40px")]),
            ], out _);
        var timing = EffectTiming.Default.With(new OptionalEffectTiming { Duration = new IterationDuration.Milliseconds(1000) }, out _);
        var animations = style.AnimationEngine.Document;
        var effect = new KeyframeEffect(item, keyframes, timing) { PseudoElement = "::marker" };
        new WebAnimation(animations, effect, animations.Timeline).Play();
        animations.AdvanceClock(FrameClockSource.Host, 0);
        animations.UpdateAnimations();
        animations.AdvanceClock(FrameClockSource.Host, 500);
        animations.UpdateAnimations();

        var marker = Markers(engine.LayoutDocument(document, new Size(800, 600), nowMs: 500)).Single();

        marker.Style!.GetColor(Starling.Css.Properties.PropertyId.Color).B.Should().BeInRange(95, 105);
        marker.Style.GetLength(Starling.Css.Properties.PropertyId.FontSize).Value.Should().BeApproximately(20, 0.5);
        marker.Style.GetLength(Starling.Css.Properties.PropertyId.PaddingLeft).Value.Should().Be(0, "padding does not apply to ::marker");
    }

    private static IEnumerable<MarkerBox> Markers(Box.Box box)
        => (box is MarkerBox marker ? [marker] : Enumerable.Empty<MarkerBox>()).Concat(box.Children.SelectMany(Markers));

    private static BlockBox LayoutList(string position, string type)
        => new LayoutEngine(new StyleEngine(new CustomPropertyRegistry())).LayoutDocument(
            HtmlParser.Parse(ListPage.Replace("POSITION", position).Replace("TYPE", type)),
            new Size(800, 600));

    // The border-box x of the first marker in page coordinates.
    private static double MarkerStartX(Box.Box root)
    {
        return Find(root, 0)!.Value;

        static double? Find(Box.Box box, double originX)
        {
            if (box is MarkerBox)
            {
                return originX + box.Frame.X;
            }

            var contentX = box is InlineBox { Metrics: not null } ? originX : originX + box.Frame.X + box.Border.Left + box.Padding.Left;
            foreach (var child in box.Children)
            {
                if (Find(child, contentX) is { } x)
                {
                    return x;
                }
            }

            return null;
        }
    }

    private static double TextStartX(Box.Box root, string text)
    {
        return Find(root, 0)!.Value;

        double? Find(Box.Box box, double originX)
        {
            if (box is TextBox textBox)
            {
                foreach (var fragment in textBox.Fragments)
                {
                    if (fragment.Text.StartsWith(text, StringComparison.Ordinal))
                    {
                        return originX + fragment.X;
                    }
                }

                return null;
            }

            var contentX = box is InlineBox { Metrics: not null } ? originX : originX + box.Frame.X + box.Border.Left + box.Padding.Left;
            foreach (var child in box.Children)
            {
                if (Find(child, contentX) is { } x)
                {
                    return x;
                }
            }

            return null;
        }
    }
}
