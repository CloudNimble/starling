// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests;

/// <summary>
/// <c>box-sizing: border-box</c> makes the sizing properties describe the
/// border box, so padding and border come out of the specified size instead
/// of adding to it. Every formatting context that reads a sizing property
/// must honour it.
/// </summary>
[TestClass]
[Spec("css-sizing-3", "https://drafts.csswg.org/css-sizing-3/#box-sizing", section: "5.1")]
public sealed class BoxSizingLayoutTests
{
    private static BlockBox Layout(string html)
        => new LayoutEngine(new StyleEngine(new CustomPropertyRegistry())).LayoutDocument(HtmlParser.Parse(html), new Size(800, 600));

    [TestMethod]
    [DataRow("display:block")]
    [DataRow("display:inline-block")]
    [DataRow("float:left")]
    [DataRow("position:absolute")]
    [DataRow("display:flex")]
    public void Border_box_width_and_height_include_padding_and_border(string display)
    {
        var root = Layout($"""
            <body style="margin:0"><div style="width:400px; height:300px; position:relative">
              <div id="t" style="{display}; box-sizing:border-box; width:100px; height:50px; padding:10px; border:2px solid">x</div>
            </div></body>
            """);

        var box = ById(root, "t");
        box.Frame.Width.Should().BeApproximately(100, 0.5);
        box.Frame.Height.Should().BeApproximately(50, 0.5);
    }

    [TestMethod]
    public void Content_box_remains_the_default()
    {
        var root = Layout("""
            <body style="margin:0"><div id="t" style="width:100px; height:50px; padding:10px; border:2px solid"></div></body>
            """);

        ById(root, "t").Frame.Width.Should().BeApproximately(124, 0.5);
        ById(root, "t").Frame.Height.Should().BeApproximately(74, 0.5);
    }

    [TestMethod]
    public void Border_box_percentage_and_min_max_sizes_include_padding()
    {
        // 50% of 400 = 200 border box. A min-width of 150 beats width:10px.
        // A max-width of 100 caps width:300px. Padding wider than the
        // specified size floors the content box at zero.
        var root = Layout("""
            <body style="margin:0"><div style="width:400px">
              <div id="p" style="box-sizing:border-box; width:50%; padding:0 20px"></div>
              <div id="min" style="box-sizing:border-box; width:10px; min-width:150px; padding:0 20px"></div>
              <div id="max" style="box-sizing:border-box; width:300px; max-width:100px; padding:0 20px"></div>
              <div id="floor" style="box-sizing:border-box; width:10px; padding:0 20px"></div>
            </div></body>
            """);

        ById(root, "p").Frame.Width.Should().BeApproximately(200, 0.5);
        ById(root, "min").Frame.Width.Should().BeApproximately(150, 0.5);
        ById(root, "max").Frame.Width.Should().BeApproximately(100, 0.5);
        ById(root, "floor").Frame.Width.Should().BeApproximately(40, 0.5);
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#flex-basis-property", section: "7.2.3")]
    public void Border_box_flex_items_use_border_box_main_and_cross_sizes()
    {
        // Google's header: a 60px border-box column item with 6px padding.
        var root = Layout("""
            <body style="margin:0">
              <div style="display:flex; flex-direction:column; height:300px">
                <div id="col" style="flex-shrink:0; box-sizing:border-box; height:60px; padding:6px; display:flex">x</div>
              </div>
              <div style="display:flex; width:400px">
                <div id="w" style="box-sizing:border-box; width:100px; height:30px; padding:0 10px"></div>
                <div id="basis" style="box-sizing:border-box; flex-basis:100px; padding:0 10px; border:1px solid"></div>
              </div>
            </body>
            """);

        ById(root, "col").Frame.Height.Should().BeApproximately(60, 0.5);
        ById(root, "w").Frame.Width.Should().BeApproximately(100, 0.5);
        ById(root, "w").Frame.Height.Should().BeApproximately(30, 0.5);
        ById(root, "basis").Frame.Width.Should().BeApproximately(100, 0.5);
    }

    [TestMethod]
    [Spec("css-sizing-3", "https://drafts.csswg.org/css-sizing-3/#min-size-properties", section: "5.2")]
    public void Inline_block_honours_border_box_min_width_and_min_height()
    {
        // Google's Sign in button: min-width 85px and min-height 40px are
        // border-box sizes that beat the short label's shrink-to-fit size.
        var root = Layout("""
            <body style="margin:0; line-height:18px">
              <a id="t" style="display:inline-block; box-sizing:border-box; min-width:85px; min-height:40px; padding:10px 12px; border:1px solid">Sign</a>
            </body>
            """);

        ById(root, "t").Frame.Width.Should().BeApproximately(85, 0.5);
        ById(root, "t").Frame.Height.Should().BeApproximately(40, 0.5);
    }

    private static Box.Box ById(Box.Box root, string id)
    {
        var hit = Find(root, id);
        hit.Should().NotBeNull($"box with id='{id}' should exist in the layout tree");
        return hit!;

        static Box.Box? Find(Box.Box node, string id)
        {
            if (node.Element?.Id == id)
            {
                return node;
            }

            foreach (var child in node.Children)
            {
                if (Find(child, id) is { } hit)
                {
                    return hit;
                }
            }

            return null;
        }
    }
}
