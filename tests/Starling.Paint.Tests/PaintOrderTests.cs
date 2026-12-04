// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Spec;
using LayoutSize = Starling.Layout.Size;

namespace Starling.Paint.Tests;

/// <summary>
/// CSS 2.2 Appendix E paint order among siblings: negative z-index, in-flow
/// boxes, positioned boxes with z-index auto or 0 in tree order, then positive
/// z-index in ascending order. Each case overlaps a green box and a red box;
/// Chrome shows green.
/// </summary>
[TestClass]
public sealed class PaintOrderTests
{
    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS22/zindex.html", section: "E.2")]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#painting", section: "4.3")]
    [DataRow("""<div style="position:relative;height:50px"><div style="position:absolute;z-index:2;inset:0;background:#0f0"></div><div style="position:absolute;z-index:1;inset:0;background:#f00"></div></div>""", 25)]
    [DataRow("""<div style="position:relative;top:50px;width:50px;height:50px;background:#0f0"></div><div style="width:50px;height:50px;background:#f00"></div>""", 75)]
    [DataRow("""<div style="width:50px;height:50px;background:#0f0"></div><div style="position:relative;z-index:-1;top:-50px;width:50px;height:50px;background:#f00"></div>""", 25)]
    [DataRow("""<div style="display:flex"><div style="z-index:1;width:50px;height:50px;background:#0f0"></div><div style="margin-left:-50px;width:50px;height:50px;background:#f00"></div></div>""", 25)]
    public void Sibling_with_the_higher_paint_layer_paints_on_top(string body, int pixelY)
    {
        using var bitmap = new Painter().RenderDocument(
            HtmlParser.Parse($"""<body style="margin:0; width:50px">{body}</body>"""), new LayoutSize(100, 100));

        bitmap.GetPixel(25, pixelY).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
    }
}
