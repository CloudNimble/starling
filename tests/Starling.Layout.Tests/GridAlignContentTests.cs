using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests;

/// <summary>
/// CSS Grid §11.6 — when a grid container has a definite block size larger than
/// its content rows, the default <c>align-content: normal/stretch</c> distributes
/// the surplus across the (auto) rows so they fill the container. A single auto
/// row then spans the full height, and <c>align-items: center</c> can centre an
/// item vertically. Regression: an item stayed pinned to the top because its row
/// was only as tall as the item.
/// </summary>
[TestClass]
public sealed class GridAlignContentTests
{
    private static BlockBox Layout(string html, Size viewport)
        => new LayoutEngine(new StyleEngine(new CustomPropertyRegistry())).LayoutDocument(HtmlParser.Parse(html), viewport);

    [TestMethod]
    public void Place_items_center_centers_item_in_both_axes_of_a_definite_height_grid()
    {
        var root = Layout("""
            <body><div id="g" style="display:grid; place-items:center; width:300px; height:200px">
              <div id="a" style="width:40px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var a = ById(root, "a")!;
        a.Frame.X.Should().BeApproximately(130, 0.5, "(300 - 40) / 2");
        a.Frame.Y.Should().BeApproximately(80, 0.5, "(200 - 40) / 2 — only works once the auto row stretches");
    }

    [TestMethod]
    public void Align_content_start_keeps_rows_content_sized()
    {
        // With an explicit non-stretch align-content the auto row is NOT grown, so
        // a top-aligned item stays at the top of the (content-sized) row.
        var root = Layout("""
            <body><div id="g" style="display:grid; align-content:start; justify-items:center; width:300px; height:200px">
              <div id="a" style="width:40px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var a = ById(root, "a")!;
        a.Frame.Y.Should().BeApproximately(0, 0.5);
    }

    [TestMethod]
    [Spec("css-align-3", "https://drafts.csswg.org/css-align-3/#distribution-grid", "5.3 Content distribution in grid containers")]
    [DataRow("center", 30, 20, 50, 30)]
    [DataRow("end", 60, 40, 80, 50)]
    [DataRow("space-between", 0, 0, 80, 50)]
    [DataRow("space-around", 15, 10, 65, 40)]
    [DataRow("space-evenly", 20, 13.33, 60, 36.67)]
    public void Content_alignment_distributes_free_space_around_the_tracks(string keyword, double firstX, double firstY, double lastX, double lastY)
    {
        // Two 20px columns in 100px and two 10px rows in 60px leave 60px and
        // 40px of free space for justify-content and align-content.
        var root = Layout($$"""
            <body><div style="display:grid; grid-template-columns:20px 20px; grid-template-rows:10px 10px; width:100px; height:60px; justify-content:{{keyword}}; align-content:{{keyword}}">
              <div id="first"></div><div></div><div></div><div id="last"></div>
            </div></body>
            """, new Size(800, 600));

        var first = ById(root, "first")!.Frame;
        var last = ById(root, "last")!.Frame;
        first.X.Should().BeApproximately(firstX, 0.01);
        first.Y.Should().BeApproximately(firstY, 0.01);
        last.X.Should().BeApproximately(lastX, 0.01);
        last.Y.Should().BeApproximately(lastY, 0.01);
    }

    [TestMethod]
    [Spec("css-align-3", "https://drafts.csswg.org/css-align-3/#overflow-values", "4.4 Overflow alignment")]
    public void Centered_track_wider_than_the_content_box_overflows_both_sides()
    {
        // A 16px icon column centred in a 28px button with 8px side padding:
        // the 12px content box is 4px too narrow, so the track starts at -2px.
        var root = Layout("""
            <body><div style="display:grid; place-content:center; grid-template-columns:16px; width:28px; height:28px; padding:0 8px; box-sizing:border-box">
              <div id="icon" style="height:16px"></div>
            </div></body>
            """, new Size(800, 600));

        var icon = ById(root, "icon")!.Frame;
        (icon.X, icon.Y).Should().Be((-2d, 6d));
    }

    private static Box.Box? ById(Box.Box root, string id)
        => FindBox(root, b => b.Element?.GetAttribute("id") == id);

    private static Box.Box? FindBox(Box.Box root, Func<Box.Box, bool> pred)
    {
        if (pred(root))
        {
            return root;
        }

        foreach (var c in root.Children)
        {
            var hit = FindBox(c, pred);
            if (hit is not null)
            {
                return hit;
            }
        }
        return null;
    }
}
