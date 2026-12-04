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
