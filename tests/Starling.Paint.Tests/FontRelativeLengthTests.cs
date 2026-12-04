// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Spec;

namespace Starling.Paint.Tests;

[TestClass]
public sealed class FontRelativeLengthTests
{
    [TestMethod]
    [Spec("css-values-4", "https://www.w3.org/TR/css-values-4/#ch", section: "6.1.1")]
    public void Ch_is_the_advance_of_zero_in_the_used_font()
    {
        var doc = HtmlParser.Parse(
            "<body style=\"margin:0;font:20px sans-serif\">" +
            "<div id=\"ch\" style=\"width:10ch;height:1px\"></div>" +
            "<span id=\"zeros\" style=\"display:inline-block\">0000000000</span></body>");
        var (root, _) = new Painter().LayoutDocumentWithStyle(doc, new Starling.Layout.Size(800, 100));

        var zeros = ById(root, "zeros").Frame.Width;
        zeros.Should().NotBeApproximately(100, 1, "the fallback ratio of 0.5em would hide a missing measurement");
        ById(root, "ch").Frame.Width.Should().BeApproximately(zeros, 0.5);
    }

    // Chrome: the OS/2 sxHeight (Open Sans 1096/2048 em).
    [TestMethod]
    [Spec("css-values-4", "https://www.w3.org/TR/css-values-4/#ex", section: "6.1.1")]
    public void Ex_is_the_x_height_of_the_used_font()
    {
        var doc = HtmlParser.Parse("<body style=\"margin:0;font:32px 'Open Sans'\"><div id=\"ex\" style=\"width:10ex;height:1px\"></div></body>");
        var (root, _) = new Painter().LayoutDocumentWithStyle(doc, new Starling.Layout.Size(800, 100));

        ById(root, "ex").Frame.Width.Should().BeApproximately(171.25, 0.01);
    }

    // CSS 2.1 §10.8.1: the box's midpoint sits half the parent's x-height above
    // the baseline. Open Sans 16px/40px: baseline 17 + floor((40 - 22) / 2) = 26,
    // so a 20px box's top is 26 - 8.5625 / 2 - 10 (Chrome: 11.719).
    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#propdef-vertical-align", section: "10.8.1")]
    public void Vertical_align_middle_uses_the_parent_x_height()
    {
        var doc = HtmlParser.Parse(
            "<body style=\"margin:0\"><div style=\"font:16px/40px 'Open Sans'\">x<span id=\"m\" style=\"display:inline-block;width:2px;height:20px;vertical-align:middle\"></span></div></body>");
        var (root, _) = new Painter().LayoutDocumentWithStyle(doc, new Starling.Layout.Size(800, 100));

        ById(root, "m").Frame.Y.Should().BeApproximately(11.71875, 0.01);
    }

    private static Starling.Layout.Box.Box ById(Starling.Layout.Box.Box root, string id)
        => TryById(root, id) ?? throw new InvalidOperationException($"no box for #{id}");

    private static Starling.Layout.Box.Box? TryById(Starling.Layout.Box.Box box, string id)
    {
        if (box.Element?.GetAttribute("id") == id)
        {
            return box;
        }

        foreach (var child in box.Children)
        {
            if (TryById(child, id) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }
}
