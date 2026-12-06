// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Html;
using Starling.Layout;
using Starling.Layout.Text;
using Starling.Spec;
using Starling.Css.PropertiesValues;
using LayoutRect = Starling.Layout.Rect;
using LayoutSize = Starling.Layout.Size;
using StyleEngine = Starling.Css.Cascade.StyleEngine;

namespace Starling.Paint.Tests;

/// <summary>
/// CSS Color 4 §14.1 <c>opacity</c> on the CPU viewport path that
/// <c>PageSession</c> paints with: the element and its descendants composite
/// as one offscreen group, then the group blends at the opacity.
/// </summary>
[TestClass]
public sealed class OpacityPaintTests
{
    private const string OpacityUrl = "https://www.w3.org/TR/css-color-4/#transparency";

    private static RenderedBitmap Paint(string body)
    {
        var document = HtmlParser.Parse($"<body style='margin:0;background:#fff'>{body}</body>");
        var root = new LayoutEngine(new StyleEngine(new CustomPropertyRegistry()), DefaultTextMeasurer.Instance)
            .LayoutDocument(document, new LayoutSize(200, 100));
        return new Painter().PaintCpuViewport(root, new LayoutRect(0, 0, 200, 100), 1f);
    }

    private static (int R, int G, int B) Pixel(RenderedBitmap bmp, int x, int y)
    {
        var i = ((y * bmp.Width) + x) * 4;
        return (bmp.Rgba[i], bmp.Rgba[i + 1], bmp.Rgba[i + 2]);
    }

    private static void ShouldBeNear(RenderedBitmap bmp, int x, int y, int r, int g, int b, string because)
    {
        var p = Pixel(bmp, x, y);
        p.R.Should().BeInRange(r - 2, r + 2, because);
        p.G.Should().BeInRange(g - 2, g + 2, because);
        p.B.Should().BeInRange(b - 2, b + 2, because);
    }

    [TestMethod]
    [Spec("css-color-4", OpacityUrl, section: "14.1")]
    [DataRow("0", 255, 255, 255)]
    [DataRow("0.5", 255, 128, 128)]
    [DataRow("50%", 255, 128, 128)]
    [DataRow("1", 255, 0, 0)]
    public void Ancestor_opacity_blends_a_red_child_over_white(string opacity, int r, int g, int b)
    {
        using var bmp = Paint($"<div style='opacity:{opacity}'><div style='width:40px;height:40px;background:#f00'></div></div>");

        ShouldBeNear(bmp, 20, 20, r, g, b, $"opacity:{opacity} scales the red child's coverage");
        ShouldBeNear(bmp, 100, 20, 255, 255, 255, "the canvas outside the child stays white");
    }

    [TestMethod]
    [Spec("css-color-4", OpacityUrl, section: "14.1")]
    public void Overlapping_descendants_composite_as_one_group()
    {
        // Lime overlaps red inside one 50% group. As a group the overlap is
        // lime at 50% over white; per-descendant alpha would leave red showing
        // through the lime (≈ 128,191,64).
        using var bmp = Paint(
            "<div style='opacity:0.5;position:relative;height:60px'>" +
            "<div style='position:absolute;left:0;top:0;width:60px;height:60px;background:#f00'></div>" +
            "<div style='position:absolute;left:30px;top:0;width:60px;height:60px;background:#0f0'></div>" +
            "</div>");

        ShouldBeNear(bmp, 10, 30, 255, 128, 128, "red alone blends at 50%");
        ShouldBeNear(bmp, 45, 30, 128, 255, 128, "the overlap shows only the top lime at 50%");
        ShouldBeNear(bmp, 80, 30, 128, 255, 128, "lime alone blends at 50%");
    }

    [TestMethod]
    [Spec("css-color-4", OpacityUrl, section: "14.1")]
    public void Nested_opacity_multiplies()
    {
        using var bmp = Paint(
            "<div style='opacity:0.5'><div style='opacity:0.5'>" +
            "<div style='width:40px;height:40px;background:#f00'></div></div></div>");

        ShouldBeNear(bmp, 20, 20, 255, 191, 191, "0.5 × 0.5 leaves a quarter of the red");
    }

    [TestMethod]
    [Spec("css-color-4", OpacityUrl, section: "14.1")]
    public void Opacity_applies_to_content_overflowing_an_empty_box()
    {
        using var bmp = Paint(
            "<div style='opacity:0.5;height:0'><div style='width:40px;height:40px;background:#f00'></div></div>");

        ShouldBeNear(bmp, 20, 20, 255, 128, 128, "the zero-height group still blends its overflow");
    }
}
