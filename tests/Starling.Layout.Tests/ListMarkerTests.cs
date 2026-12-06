using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.CounterStyle;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Layout.Text;
using Starling.Layout.Tree;
using Starling.Spec;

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

    private static BlockBox LayoutList(string position, string type)
        => new LayoutEngine(new StyleEngine()).LayoutDocument(
            HtmlParser.Parse(ListPage.Replace("POSITION", position).Replace("TYPE", type)),
            new Size(800, 600));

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
