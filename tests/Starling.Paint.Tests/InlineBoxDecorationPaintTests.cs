// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Html;
using Starling.Spec;
using LayoutSize = Starling.Layout.Size;

namespace Starling.Paint.Tests;

/// <summary>
/// Backgrounds and borders of non-atomic inline boxes (<c>display:inline</c>),
/// painted per line fragment.
/// </summary>
[TestClass]
public sealed class InlineBoxDecorationPaintTests
{
    private const string Page = "<body style=\"margin:0;font:16px/24px Arial;background:#fff;color:#000\">";

    private static RenderedBitmap Render(string body, int width = 300, int height = 100)
        => new Painter().RenderDocument(HtmlParser.Parse(Page + body + "</body>"), new LayoutSize(width, height));

    private static bool IsColor(RenderedBitmap bmp, int x, int y, (byte R, byte G, byte B) color)
    {
        var (r, g, b, _) = bmp.GetPixel(x, y);
        return r == color.R && g == color.G && b == color.B;
    }

    private static bool IsInk(RenderedBitmap bmp, int x, int y)
    {
        var (r, g, b, _) = bmp.GetPixel(x, y);
        return r < 80 && g < 80 && b < 80;
    }

    /// <summary>Bounding box (left, top, right, bottom; inclusive) of the pixels
    /// in rows [<paramref name="top"/>, <paramref name="bottom"/>) that match, or null.</summary>
    private static (int Left, int Top, int Right, int Bottom)? Bounds(
        RenderedBitmap bmp, Func<int, int, bool> match, int top = 0, int? bottom = null)
    {
        int left = int.MaxValue, minY = int.MaxValue, right = -1, maxY = -1;
        for (var y = top; y < (bottom ?? bmp.Height); y++)
        {
            for (var x = 0; x < bmp.Width; x++)
            {
                if (match(x, y))
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }
            }
        }

        return right < 0 ? null : (left, minY, right, maxY);
    }

    [TestMethod]
    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#the-background-color", section: "2.1")]
    [Spec("css2", "https://www.w3.org/TR/CSS2/visudet.html#inline-non-replaced", section: "10.6.1")]
    public void Inline_span_paints_its_background_behind_its_text()
    {
        (byte, byte, byte) orange = (0xff, 0xcc, 0x99);
        using var bmp = Render("<p style=\"margin:0\">a <span style=\"background:#fc9\">plain span</span> b</p>");

        var bg = Bounds(bmp, (x, y) => IsColor(bmp, x, y, orange));
        bg.Should().NotBeNull("the span's background paints");
        var spanInk = Bounds(bmp, (x, y) => IsInk(bmp, x, y) && x > bg!.Value.Left && x < bg.Value.Right);

        // The content area holds the glyphs and stays inside the 24px line.
        bg!.Value.Top.Should().BeLessThanOrEqualTo(spanInk!.Value.Top);
        bg.Value.Bottom.Should().BeGreaterThanOrEqualTo(spanInk.Value.Bottom);
        bg.Value.Top.Should().BeGreaterThan(0);
        bg.Value.Bottom.Should().BeLessThan(23);
        IsColor(bmp, 1, 12, orange).Should().BeFalse("the text before the span has no background");
    }

    [TestMethod]
    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#the-background-color", section: "2.1")]
    [Spec("css-break-3", "https://www.w3.org/TR/css-break-3/#break-decoration", section: "5.4")]
    public void Inline_span_that_wraps_paints_a_background_on_each_line_fragment()
    {
        (byte, byte, byte) orange = (0xff, 0x99, 0x00);
        using var bmp = Render("<p style=\"margin:0;width:80px\">x <span style=\"background:#f90\">aaaa bbbbbb</span></p>");

        var first = Bounds(bmp, (x, y) => IsColor(bmp, x, y, orange), 0, 24);
        var second = Bounds(bmp, (x, y) => IsColor(bmp, x, y, orange), 24, 48);
        first.Should().NotBeNull("the first line fragment paints");
        second.Should().NotBeNull("the second line fragment paints");

        // box-decoration-break: slice — the second fragment starts at the line's
        // start edge. The first ends with "aaaa": the collapsible space where the
        // line breaks is removed and paints nothing (CSS Text 3 §4.1.2).
        second!.Value.Left.Should().Be(0);
        var firstInk = Bounds(bmp, (x, y) => IsInk(bmp, x, y), 0, 24);
        first!.Value.Right.Should().BeLessThanOrEqualTo(firstInk!.Value.Right + 2);
        IsColor(bmp, 1, 12, orange).Should().BeFalse("\"x \" precedes the span");
    }

    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS2/visudet.html#inline-non-replaced", section: "10.6.1")]
    [Spec("css2", "https://www.w3.org/TR/CSS2/box.html#padding-properties", section: "8.4")]
    [Spec("css-break-3", "https://www.w3.org/TR/css-break-3/#break-decoration", section: "5.4")]
    public void Inline_span_padding_and_border_surround_its_content_area_and_push_text_apart()
    {
        (byte, byte, byte) green = (0x00, 0xff, 0x00);
        (byte, byte, byte) red = (0xff, 0x00, 0x00);
        const string before = "<p style=\"margin:0;padding:20px\">a <span style=\"background:#0f0";
        const string after = "\">pad</span> b</p>";
        using var plain = Render(before + after);
        using var framed = Render(before + ";padding:4px 10px;border:3px solid #f00" + after);

        var content = Bounds(plain, (x, y) => IsColor(plain, x, y, green))!.Value;
        var border = Bounds(framed, (x, y) => IsColor(framed, x, y, red))!.Value;
        var padding = Bounds(framed, (x, y) => IsColor(framed, x, y, green))!.Value;

        // Vertical padding and border extend the content area without moving it
        // (they do not change the line box). Horizontally the start edge sits
        // where the content began, and the content shifts by 3 + 10 px.
        border.Should().Be((content.Left, content.Top - 7, content.Right + 26, content.Bottom + 7));
        padding.Should().Be((content.Left + 3, content.Top - 4, content.Right + 23, content.Bottom + 4));

        var plainSpanInk = Bounds(plain, (x, y) => IsInk(plain, x, y) && x >= content.Left && x <= content.Right)!.Value;
        var framedSpanInk = Bounds(framed, (x, y) => IsInk(framed, x, y) && x >= padding.Left && x <= padding.Right)!.Value;
        framedSpanInk.Left.Should().Be(plainSpanInk.Left + 13, "the span's text starts after its start border and padding");
        framedSpanInk.Right.Should().Be(plainSpanInk.Right + 13);

        var plainInkRight = Bounds(plain, (x, y) => IsInk(plain, x, y))!.Value.Right;
        var framedInkRight = Bounds(framed, (x, y) => IsInk(framed, x, y))!.Value.Right;
        framedInkRight.Should().Be(plainInkRight + 26, "\" b\" follows the span's end padding and border");
    }
}
