using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Spec;
using Starling.Css.PropertiesValues;
namespace Starling.Layout.Tests.Flex;

/// <summary>
/// Single-line flex tests. The flex container is always inside <c>&lt;body&gt;</c>
/// (which has the UA's 8px margin), so child frames are inspected in the
/// flex container's content-box coordinates — <c>Frame.X = 0</c> is the
/// container's left content edge.
/// </summary>
[TestClass]
public sealed class FlexLayoutTests
{
    private static LayoutEngine NewEngine() => new(new StyleEngine(new CustomPropertyRegistry()));

    private static BlockBox Layout(string html, Size viewport)
        => NewEngine().LayoutDocument(HtmlParser.Parse(html), viewport);

    [TestMethod]
    public void Row_with_no_flex_grow_places_children_at_their_explicit_widths_left_aligned()
    {
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px">
              <div style="width:100px; height:40px"></div>
              <div style="width:80px;  height:40px"></div>
              <div style="width:120px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items.Should().HaveCount(3);
        items[0].Frame.X.Should().BeApproximately(0, 0.5);
        items[0].Frame.Width.Should().BeApproximately(100, 0.5);
        items[1].Frame.X.Should().BeApproximately(100, 0.5);
        items[1].Frame.Width.Should().BeApproximately(80, 0.5);
        items[2].Frame.X.Should().BeApproximately(180, 0.5);
        items[2].Frame.Width.Should().BeApproximately(120, 0.5);
    }

    [TestMethod]
    public void Justify_content_center_centers_the_row()
    {
        // 600px container, three 100px items → used 300, free 300, leading 150.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px; justify-content:center">
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.X.Should().BeApproximately(150, 0.5);
        items[1].Frame.X.Should().BeApproximately(250, 0.5);
        items[2].Frame.X.Should().BeApproximately(350, 0.5);
    }

    [TestMethod]
    public void Justify_content_flex_end_packs_at_end()
    {
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px; justify-content:flex-end">
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.X.Should().BeApproximately(400, 0.5);
        items[1].Frame.X.Should().BeApproximately(500, 0.5);
    }

    [TestMethod]
    public void Justify_content_space_between_puts_no_gap_at_edges()
    {
        // 600px - 3 * 100px = 300 free; split into 2 between-gaps = 150 each.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px; justify-content:space-between">
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.X.Should().BeApproximately(0, 0.5);
        items[1].Frame.X.Should().BeApproximately(250, 0.5);
        items[2].Frame.X.Should().BeApproximately(500, 0.5);
    }

    [TestMethod]
    public void Justify_content_space_around_puts_half_gap_at_edges()
    {
        // 600 - 300 = 300 free; per-item slot = 100; half = 50 leading.
        // Positions: 50, 50+100+100 = 250, 250+100+100 = 450.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px; justify-content:space-around">
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.X.Should().BeApproximately(50, 0.5);
        items[1].Frame.X.Should().BeApproximately(250, 0.5);
        items[2].Frame.X.Should().BeApproximately(450, 0.5);
    }

    [TestMethod]
    public void Three_flex_one_children_split_container_equally()
    {
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px">
              <div style="flex:1; height:40px"></div>
              <div style="flex:1; height:40px"></div>
              <div style="flex:1; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.Width.Should().BeApproximately(200, 0.5);
        items[1].Frame.Width.Should().BeApproximately(200, 0.5);
        items[2].Frame.Width.Should().BeApproximately(200, 0.5);
        items[0].Frame.X.Should().BeApproximately(0, 0.5);
        items[1].Frame.X.Should().BeApproximately(200, 0.5);
        items[2].Frame.X.Should().BeApproximately(400, 0.5);
    }

    [TestMethod]
    public void Mixed_flex_grow_distributes_free_space_proportionally()
    {
        // flex:2 + flex:1 + flex:1 (all basis 0) → 50/25/25 split of 800px.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:800px; height:40px">
              <div style="flex:2; height:40px"></div>
              <div style="flex:1; height:40px"></div>
              <div style="flex:1; height:40px"></div>
            </div></body>
            """, new Size(900, 600));

        var items = FlexChildren(root);
        items[0].Frame.Width.Should().BeApproximately(400, 0.5);
        items[1].Frame.Width.Should().BeApproximately(200, 0.5);
        items[2].Frame.Width.Should().BeApproximately(200, 0.5);
    }

    [TestMethod]
    public void Align_items_center_centers_short_child_cross_axis()
    {
        // Container 100px tall, child 40px tall → cross offset = 30.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:100px; align-items:center">
              <div style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.Y.Should().BeApproximately(30, 0.5);
        items[0].Frame.Height.Should().BeApproximately(40, 0.5);
    }

    [TestMethod]
    public void Align_items_stretch_fills_container_cross_size_when_height_auto()
    {
        // No explicit child height → stretch to container's 100px.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:100px">
              <div style="width:100px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.Height.Should().BeApproximately(100, 0.5);
    }

    [TestMethod]
    public void Flex_direction_column_stacks_main_axis_vertically()
    {
        var root = Layout("""
            <body><div id="c" style="display:flex; flex-direction:column; width:400px; height:300px">
              <div style="width:200px; height:50px"></div>
              <div style="width:200px; height:60px"></div>
              <div style="width:200px; height:70px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.Y.Should().BeApproximately(0, 0.5);
        items[1].Frame.Y.Should().BeApproximately(50, 0.5);
        items[2].Frame.Y.Should().BeApproximately(110, 0.5);
    }

    [TestMethod]
    public void Column_with_auto_height_and_justify_center_packs_items_from_the_top()
    {
        // Regression: a `flex-direction: column` container with `height: auto`
        // has an INDEFINITE main size. It must size to its content, not fall back
        // to the viewport height. Before the fix the viewport height (600) became
        // the column's main size, so `justify-content: center` distributed ~270px
        // of phantom free space and shoved the items far below the box
        // (angular.dev's nav-button icon/label landing at y≈422 in a 96px box).
        var root = Layout("""
            <body><div id="c" style="display:flex; flex-direction:column;
                        align-items:center; justify-content:center; width:120px">
              <div style="width:16px; height:16px"></div>
              <div style="width:40px; height:14px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        // Items pack from the main-start edge: there is no free space to
        // distribute, so justify-content is a no-op.
        items[0].Frame.Y.Should().BeApproximately(0, 0.5);
        items[1].Frame.Y.Should().BeApproximately(16, 0.5);

        // The container sizes its content box to the stacked item heights.
        var container = FindBox(root, b => b.Element?.GetAttribute("id") == "c")!;
        container.Frame.Height.Should().BeApproximately(30, 0.5);
    }

    [TestMethod]
    public void Column_with_auto_height_and_min_height_distributes_only_the_real_slack()
    {
        // A `min-height` floor gives a column a definite minimum: justify-content
        // distributes the slack between the content (30px) and the floor (100px),
        // i.e. 70px, centering it (35px leading) — but never the viewport height.
        var root = Layout("""
            <body><div id="c" style="display:flex; flex-direction:column;
                        justify-content:center; min-height:100px; width:120px">
              <div style="width:16px; height:16px"></div>
              <div style="width:40px; height:14px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.Y.Should().BeApproximately(35, 0.5);
        items[1].Frame.Y.Should().BeApproximately(51, 0.5);

        var container = FindBox(root, b => b.Element?.GetAttribute("id") == "c")!;
        container.Frame.Height.Should().BeApproximately(100, 0.5);
    }

    [TestMethod]
    public void Flex_direction_row_reverse_reverses_visual_order_but_keeps_paint_order()
    {
        // Reverse direction: the items are positioned right-to-left visually,
        // but the box-tree order (children[0..n]) stays paint-order.
        var root = Layout("""
            <body><div id="c" style="display:flex; flex-direction:row-reverse; width:600px; height:40px">
              <div id="a" style="width:100px; height:40px"></div>
              <div id="b" style="width:100px; height:40px"></div>
              <div id="d" style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        // children order in the box tree is a, b, d (paint order preserved).
        var container = FindBox(root, b => b.Element?.GetAttribute("id") == "c")!;
        var children = container.Children.OfType<BlockBox>().ToList();
        children[0].Element!.GetAttribute("id").Should().Be("a");
        children[1].Element!.GetAttribute("id").Should().Be("b");
        children[2].Element!.GetAttribute("id").Should().Be("d");

        // Visually: a at the rightmost slot, d at the leftmost.
        var aBox = children[0];
        var bBox = children[1];
        var dBox = children[2];
        aBox.Frame.X.Should().BeApproximately(500, 0.5);
        bBox.Frame.X.Should().BeApproximately(400, 0.5);
        dBox.Frame.X.Should().BeApproximately(300, 0.5);
    }

    [TestMethod]
    public void Gap_adds_space_between_items_but_not_at_ends()
    {
        // 600px container, 3 * 100px items + 2 * 10px gaps = 320; left-aligned.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px; gap:10px">
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.X.Should().BeApproximately(0, 0.5);
        items[1].Frame.X.Should().BeApproximately(110, 0.5);
        items[2].Frame.X.Should().BeApproximately(220, 0.5);
    }

    [TestMethod]
    public void Gap_combined_with_space_between_respects_gap_as_minimum()
    {
        // 3 * 100 + 2 * 10 = 320 consumed, 280 free, split into 2 between
        // distributions = 140 added on top of the 10px gap → between = 150.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px; gap:10px; justify-content:space-between">
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
              <div style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.X.Should().BeApproximately(0, 0.5);
        items[1].Frame.X.Should().BeApproximately(250, 0.5);
        items[2].Frame.X.Should().BeApproximately(500, 0.5);

        // gap as minimum: distance between adjacent items >= 10px.
        (items[1].Frame.X - (items[0].Frame.X + items[0].Frame.Width))
            .Should().BeGreaterThanOrEqualTo(10);
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-main-item", section: "9.2")]
    public void Item_margins_offset_the_item_and_count_in_the_outer_main_size()
    {
        // Outer sizes: 8 + 100 + 12 and 20 + 50, so B starts at 140. With
        // flex-end the 190px of outer size leaves 410px of free space.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px">
              <div style="width:100px; height:40px; margin:0 12px 0 8px"></div>
              <div style="width:50px; height:40px; margin-left:20px"></div>
            </div>
            <div id="e" style="display:flex; width:600px; height:40px; justify-content:flex-end">
              <div id="e1" style="width:100px; height:40px; margin:0 12px 0 8px"></div>
              <div id="e2" style="width:50px; height:40px; margin-left:20px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.X.Should().BeApproximately(8, 0.5);
        items[1].Frame.X.Should().BeApproximately(140, 0.5);
        FindBox(root, b => b.Element?.Id == "e1")!.Frame.X.Should().BeApproximately(418, 0.5);
        FindBox(root, b => b.Element?.Id == "e2")!.Frame.X.Should().BeApproximately(550, 0.5);
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-flex", section: "9.7")]
    public void Item_margins_reduce_free_space_and_the_stretched_cross_size()
    {
        // 300 - 10 - 30 = 260px for a growing item; stretch fills 40 - 5 - 7.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:300px; height:40px">
              <div style="flex:1; margin:5px 30px 7px 10px"></div>
            </div></body>
            """, new Size(800, 600));

        var item = FlexChildren(root)[0];
        item.Frame.X.Should().BeApproximately(10, 0.5);
        item.Frame.Width.Should().BeApproximately(260, 0.5);
        item.Frame.Y.Should().BeApproximately(5, 0.5);
        item.Frame.Height.Should().BeApproximately(28, 0.5);
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#align-items-property", section: "8.3")]
    public void Centered_item_aligns_its_margin_box_in_the_line()
    {
        // Margin box is 10 + 10 = 20 tall in a 40px line: it starts at 10, so
        // the border box starts at 20. Column direction uses the same margins.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:300px; height:40px; align-items:center">
              <div style="width:10px; height:10px; margin-top:10px"></div>
            </div>
            <div style="display:flex; flex-direction:column; width:300px">
              <div id="k1" style="height:10px; margin:4px 0 6px 3px"></div>
              <div id="k2" style="height:10px; margin-top:5px"></div>
            </div></body>
            """, new Size(800, 600));

        FlexChildren(root)[0].Frame.Y.Should().BeApproximately(20, 0.5);
        var k1 = FindBox(root, b => b.Element?.Id == "k1")!;
        var k2 = FindBox(root, b => b.Element?.Id == "k2")!;
        k1.Frame.X.Should().BeApproximately(3, 0.5);
        k1.Frame.Width.Should().BeApproximately(297, 0.5);
        k2.Frame.Y.Should().BeApproximately(k1.Frame.Y + 10 + 6 + 5, 0.5);
    }

    [TestMethod]
    public void Anonymous_flex_item_wrapping_inline_run_does_not_inherit_container_width()
    {
        // Regression: mcmaster's .category-tile is `display:flex; width:100%`
        // holding an inline <img>/text run + a sibling. The anonymous box that
        // wraps the inline run used to inherit the container's ComputedStyle —
        // including its `width` — so flex read that as the wrapper's flex-basis,
        // ballooning it to (nearly) the whole row and shoving the sibling to the
        // far right edge. The wrapper must instead shrink to its content width.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:300px; height:40px">
              x<div style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var container = FindBox(root, b => b.Element?.GetAttribute("id") == "c")!;
        var anon = container.Children.First(c => c.Kind == BoxKind.AnonymousBlock);
        var sized = container.Children.OfType<BlockBox>().First();

        // The wrapper hugs its tiny text content, nowhere near the 300px row.
        anon.Frame.Width.Should().BeLessThan(100);
        // The sized sibling therefore sits right after it, not pushed rightward.
        sized.Frame.X.Should().BeLessThan(100);
        sized.Frame.Width.Should().BeApproximately(100, 0.5);
    }

    [TestMethod]
    public void Flex_wrap_breaks_overflowing_items_onto_multiple_lines()
    {
        // 300px row with flex-wrap: two 200px items can't share a line, so the
        // second drops below the first line (whose cross size is 40px).
        var root = Layout("""
            <body><div id="c" style="display:flex; flex-wrap:wrap; width:300px">
              <div style="width:200px; height:40px"></div>
              <div style="width:200px; height:50px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.X.Should().BeApproximately(0, 0.5);
        items[0].Frame.Y.Should().BeApproximately(0, 0.5);
        items[1].Frame.X.Should().BeApproximately(0, 0.5);
        items[1].Frame.Y.Should().BeApproximately(40, 0.5);

        // Container height grows to enclose both lines (40 + 50).
        var container = FindBox(root, b => b.Element?.GetAttribute("id") == "c")!;
        container.Frame.Height.Should().BeApproximately(90, 0.5);
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-main-item", section: "9.2")]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-line-break", section: "9.3")]
    public void Percentage_flex_basis_resolves_against_the_container_and_wraps_onto_its_own_line()
    {
        // The 100% basis is 600px, so with its 42px of padding and border the
        // item cannot join the first line and fills the second line alone.
        var root = Layout("""
            <body><div id="c" style="display:flex; flex-wrap:wrap; gap:16px; width:600px">
              <div style="flex:1 1 100px; height:40px"></div>
              <div style="flex:1 1 100px; height:40px"></div>
              <div style="flex:1 1 100px; height:40px"></div>
              <div id="w" style="flex:1 1 100%; height:40px; padding:0 20px; border:1px solid"></div>
            </div></body>
            """, new Size(800, 600));

        var wide = FindBox(root, b => b.Element?.Id == "w")!;
        wide.Frame.X.Should().BeApproximately(0, 0.5);
        wide.Frame.Y.Should().BeApproximately(56, 0.5);
        wide.Frame.Width.Should().BeApproximately(600, 0.5);
    }

    [TestMethod]
    public void Nowrap_keeps_overflowing_items_on_a_single_line()
    {
        // Without flex-wrap (and with shrink disabled) the items overflow on one
        // line rather than wrapping.
        var root = Layout("""
            <body><div id="c" style="display:flex; width:300px; height:40px">
              <div style="width:200px; height:40px; flex-shrink:0"></div>
              <div style="width:200px; height:40px; flex-shrink:0"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items[0].Frame.Y.Should().BeApproximately(0, 0.5);
        items[1].Frame.Y.Should().BeApproximately(0, 0.5);
        items[1].Frame.X.Should().BeApproximately(200, 0.5);
    }

    [TestMethod]
    public void Order_reorders_items_for_layout_but_keeps_paint_order()
    {
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px">
              <div id="a" style="width:100px; height:40px; order:2"></div>
              <div id="b" style="width:100px; height:40px; order:1"></div>
            </div></body>
            """, new Size(800, 600));

        var container = FindBox(root, b => b.Element?.GetAttribute("id") == "c")!;
        var children = container.Children.OfType<BlockBox>().ToList();

        // Paint order (box-tree order) stays document order: a, b.
        children[0].Element!.GetAttribute("id").Should().Be("a");
        children[1].Element!.GetAttribute("id").Should().Be("b");

        // Layout order follows `order`: b (1) at the start, a (2) after it.
        children.First(c => c.Element!.GetAttribute("id") == "b").Frame.X.Should().BeApproximately(0, 0.5);
        children.First(c => c.Element!.GetAttribute("id") == "a").Frame.X.Should().BeApproximately(100, 0.5);
    }

    [TestMethod]
    public void Flex_item_min_width_is_honored_over_a_smaller_basis()
    {
        // min-width:200 wins over the 50px width and isn't over-grown by its
        // neighbour (regression for collapsing footer link groups).
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; height:40px">
              <div id="m" style="width:50px; min-width:200px; height:40px"></div>
              <div id="n" style="width:100px; height:40px"></div>
            </div></body>
            """, new Size(800, 600));

        var items = FlexChildren(root);
        items.First(b => b.Element?.GetAttribute("id") == "m").Frame.Width.Should().BeApproximately(200, 0.5);
        items.First(b => b.Element?.GetAttribute("id") == "n").Frame.X.Should().BeApproximately(200, 0.5);
    }

    [TestMethod]
    [Spec("css-sizing-4", "https://drafts.csswg.org/css-sizing-4/#aspect-ratio", section: "5")]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-cross-item", section: "9.4")]
    public void Row_item_with_aspect_ratio_transfers_its_main_size_into_its_cross_size()
    {
        var root = Layout("""
            <body><div id="c" style="display:flex; width:600px; align-items:flex-start">
              <div id="a" style="width:180px; aspect-ratio: 9 / 10"><div id="half" style="height:50%"></div></div>
              <div id="b" style="flex:1; aspect-ratio: 2 / 1"></div>
              <div id="s" style="width:180px; aspect-ratio: 9 / 10; contain:size"><div style="height:400px"></div></div>
            </div></body>
            """, new Size(800, 600));

        FindBox(root, b => b.Element?.GetAttribute("id") == "a")!.Frame.Height.Should().BeApproximately(200, 0.5);
        FindBox(root, b => b.Element?.GetAttribute("id") == "half")!.Frame.Height.Should().BeApproximately(100, 0.5,
            "the ratio-derived height is definite for percentage children");
        var grown = FindBox(root, b => b.Element?.GetAttribute("id") == "b")!.Frame;
        grown.Height.Should().BeApproximately(grown.Width / 2, 0.5, "the transfer uses the flexed main size");
        FindBox(root, b => b.Element?.GetAttribute("id") == "s")!.Frame.Height.Should().BeApproximately(200, 0.5,
            "size containment removes the content-based floor");
    }

    [TestMethod]
    [Spec("css-sizing-4", "https://drafts.csswg.org/css-sizing-4/#aspect-ratio", section: "5")]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-main-item", section: "9.2")]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#min-size-auto", section: "4.5")]
    public void Column_item_with_aspect_ratio_transfers_a_definite_cross_size_into_its_main_size()
    {
        var root = Layout("""
            <body><div id="c" style="display:flex; flex-direction:column; width:300px">
              <div id="fixed" style="width:180px; aspect-ratio: 9 / 10"></div>
              <div id="stretched" style="aspect-ratio: 3 / 1"></div>
              <div id="tall" style="width:180px; aspect-ratio: 9 / 10"><div style="height:400px"></div></div>
            </div>
            <div style="display:flex; flex-direction:column; align-items:flex-start">
              <div id="wide" style="height:100px; aspect-ratio: 2 / 1"></div>
            </div></body>
            """, new Size(800, 600));

        FindBox(root, b => b.Element?.GetAttribute("id") == "fixed")!.Frame.Height.Should().BeApproximately(200, 0.5);
        FindBox(root, b => b.Element?.GetAttribute("id") == "stretched")!.Frame.Height.Should().BeApproximately(100, 0.5,
            "a stretched cross size is definite and transfers through the ratio");
        FindBox(root, b => b.Element?.GetAttribute("id") == "tall")!.Frame.Height.Should().BeApproximately(400, 0.5,
            "the automatic minimum is the content size, not capped at the transferred size");
        FindBox(root, b => b.Element?.GetAttribute("id") == "wide")!.Frame.Width.Should().BeApproximately(200, 0.5,
            "a definite height transfers into the auto cross size");
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-cross-line", section: "9.4")]
    public void Row_container_min_and_max_height_clamp_its_auto_cross_size()
    {
        var root = Layout("""
            <body style="margin:0">
              <div id="row" style="display:flex; align-items:center; min-height:68px">
                <div id="mid" style="height:20px; width:10px"></div>
                <div id="str" style="align-self:stretch; width:10px"></div>
              </div>
              <div id="cap" style="display:flex; align-items:center; max-height:30px"><div id="big" style="height:50px; width:10px"></div></div>
              <div id="wrapped" style="display:flex; flex-wrap:wrap; align-items:center; min-height:68px"><div id="wmid" style="height:20px; width:10px"></div></div>
            </body>
            """, new Size(800, 600));

        Box.Box ById(string id) => FindBox(root, b => b.Element?.GetAttribute("id") == id)!;
        ById("row").Frame.Height.Should().BeApproximately(68, 0.5, "min-height raises the auto cross size");
        ById("mid").Frame.Y.Should().BeApproximately(24, 0.5, "the single line takes the clamped cross size, so center uses 68px");
        ById("str").Frame.Height.Should().BeApproximately(68, 0.5);
        ById("cap").Frame.Height.Should().BeApproximately(30, 0.5, "max-height caps the auto cross size");
        ById("big").Frame.Y.Should().BeApproximately(-10, 0.5);
        ById("wrapped").Frame.Height.Should().BeApproximately(68, 0.5);
        ById("wmid").Frame.Y.Should().BeApproximately(24, 0.5, "align-content: normal stretches the line into the clamped size");
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-main-item", section: "9.2")]
    public void Column_item_content_height_is_measured_at_its_used_width()
    {
        // Each item's text wraps to two 10px lines at its 60px used width and
        // fits one line at the 400px container width.
        var root = Layout("""
            <body style="margin:0; font:10px/10px monospace">
              <div id="c1" style="display:flex; flex-direction:column; width:400px"><p id="p1" style="margin:0; max-width:60px">aaaa aaaa aaaa aaaa</p></div>
              <div id="c2" style="display:flex; flex-direction:column; width:400px"><p id="p2" style="margin:0 0 0 340px">aaaa aaaa aaaa aaaa</p></div>
              <div id="c3" style="display:flex; flex-direction:column; width:400px"><p id="p3" style="margin:0; padding-left:340px">aaaa aaaa aaaa aaaa</p></div>
            </body>
            """, new Size(800, 600));

        Box.Box ById(string id) => FindBox(root, b => b.Element?.GetAttribute("id") == id)!;
        ById("p1").Frame.Height.Should().BeApproximately(20, 0.5, "max-width caps the width the text wraps in");
        ById("c1").Frame.Height.Should().BeApproximately(20, 0.5);
        ById("p2").Frame.Height.Should().BeApproximately(20, 0.5, "the margin narrows the stretched width");
        ById("p3").Frame.Height.Should().BeApproximately(20, 0.5, "the padding narrows the content width");
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#intrinsic-main-sizes", section: "9.9.1")]
    public void Min_content_width_of_a_flex_container_sums_its_items_contributions()
    {
        // Each item is a 32px box; laid out at zero width it would shrink to
        // nothing, but its min-content contribution is its preferred width.
        var root = Layout("""
            <body style="margin:0">
              <div id="flat" style="width:min-content; display:flex"><div style="width:32px; height:8px"></div></div>
              <div id="nested" style="width:min-content; display:flex"><div style="display:flex; margin-right:16px"><div style="width:32px; height:8px"></div></div></div>
              <div id="block" style="width:min-content; display:flex"><div><div style="width:32px; height:8px"></div></div></div>
              <div style="display:flex; width:400px">
                <div id="logo" style="display:flex"><div style="display:flex; margin-right:16px"><div style="width:32px; height:32px"></div></div></div>
                <div style="width:100%; flex:auto"><div style="width:380px; height:5px"></div></div>
              </div>
            </body>
            """, new Size(800, 600));

        Box.Box ById(string id) => FindBox(root, b => b.Element?.GetAttribute("id") == id)!;
        ById("flat").Frame.Width.Should().BeApproximately(32, 0.5);
        ById("nested").Frame.Width.Should().BeApproximately(48, 0.5, "the item's margin is part of its contribution");
        ById("block").Frame.Width.Should().BeApproximately(32, 0.5);
        ById("logo").Frame.Width.Should().BeApproximately(48, 0.5, "the automatic minimum keeps the item at its min-content width");
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#min-size-auto", section: "4.5")]
    public void Automatic_minimum_is_not_capped_by_a_zero_flex_basis()
    {
        const string word = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var root = Layout($"""
            <body style="margin:0">
              <div id="ref" style="width:min-content">{word}</div>
              <div style="display:flex; width:300px"><div id="long" style="flex:1">{word}</div><div id="short" style="flex:1">b</div></div>
              <div style="display:flex; width:300px"><div id="capped" style="flex:1; max-width:200px">{word}</div><div id="rest" style="flex:1">b</div></div>
              <div style="display:flex; width:300px"><div id="clip" style="flex:1; overflow:hidden">{word}</div><div id="clipRest" style="flex:1">b</div></div>
            </body>
            """, new Size(800, 600));

        Box.Box ById(string id) => FindBox(root, b => b.Element?.GetAttribute("id") == id)!;
        var minContent = ById("ref").Frame.Width;
        minContent.Should().BeGreaterThan(300, "the word is wider than the container");
        ById("long").Frame.Width.Should().BeApproximately(minContent, 0.5, "the automatic minimum is the min-content width");
        ById("short").Frame.X.Should().BeApproximately(minContent, 0.5);
        ById("capped").Frame.Width.Should().BeApproximately(200, 0.5, "max-width caps the content size suggestion");
        ById("rest").Frame.Width.Should().BeApproximately(100, 0.5);
        ById("clip").Frame.Width.Should().BeApproximately(150, 0.5, "a clipping item has no automatic minimum");
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#resolve-flexible-lengths", section: "9.7")]
    public void Shrinking_is_weighted_by_flex_shrink_times_base_size()
    {
        // 200 + 300 overflow a 300px line by 200. Each item gives up its share
        // of flex-shrink × base size: 200/500 and 300/500.
        var root = Layout("""
            <body style="margin:0">
              <div style="display:flex; width:300px"><div id="a" style="width:200px; min-width:0"></div><div id="b" style="width:100%; min-width:0"></div></div>
              <div style="display:flex; width:300px"><div id="c" style="width:200px; min-width:0; flex-shrink:2"></div><div id="d" style="width:200px; min-width:0"></div></div>
            </body>
            """, new Size(800, 600));

        Box.Box ById(string id) => FindBox(root, b => b.Element?.GetAttribute("id") == id)!;
        ById("a").Frame.Width.Should().BeApproximately(120, 0.5);
        ById("b").Frame.Width.Should().BeApproximately(180, 0.5);
        // Overflow 100, scaled factors 400 and 200.
        ById("c").Frame.Width.Should().BeApproximately(200 - 100 * 400 / 600d, 0.5);
        ById("d").Frame.Width.Should().BeApproximately(200 - 100 * 200 / 600d, 0.5);
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-main-item", section: "9.2")]
    public void Content_flex_base_size_is_not_limited_to_the_container_width()
    {
        const string text = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var root = Layout($"""
            <body style="margin:0">
              <div id="ref" style="width:max-content; white-space:nowrap">{text}</div>
              <div style="display:flex; width:300px"><div id="none" style="flex:none"><div style="width:400px; height:5px"></div></div><div id="after" style="flex:none; width:10px; height:5px"></div></div>
              <div style="display:flex; width:300px"><div id="nowrap" style="white-space:nowrap">{text}</div><div id="menu" style="width:100%; flex:auto">b</div></div>
              <div style="display:flex; width:300px; overflow:hidden"><div id="group" style="display:flex; flex-shrink:0; gap:10px"><div style="width:150px; height:5px; flex:none"></div><div style="width:150px; height:5px; flex:none"></div></div></div>
            </body>
            """, new Size(800, 600));

        Box.Box ById(string id) => FindBox(root, b => b.Element?.GetAttribute("id") == id)!;
        var maxContent = ById("ref").Frame.Width;
        maxContent.Should().BeGreaterThan(300, "the text is wider than the container");
        ById("none").Frame.Width.Should().BeApproximately(400, 0.5);
        ById("after").Frame.X.Should().BeApproximately(400, 0.5, "the inflexible item overflows the line");
        ById("nowrap").Frame.Width.Should().BeApproximately(maxContent, 0.5, "the automatic minimum is the unwrapped text width");
        ById("menu").Frame.X.Should().BeApproximately(maxContent, 0.5);
        ById("group").Frame.Width.Should().BeApproximately(310, 0.5, "a flex-shrink:0 item keeps its max-content size");
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#min-size-auto", section: "4.5")]
    public void Column_items_keep_their_content_height_through_the_initial_min_height()
    {
        // Three 20px lines overflow a 40px column. The initial min-height is
        // auto, so the items do not shrink; min-height:0 lets them. On a box
        // with an aspect ratio, min-height:0 also removes the content floor.
        var root = Layout("""
            <body style="margin:0; font-size:16px; line-height:20px">
              <div style="display:flex; flex-direction:column; height:40px"><div id="a">a</div><div id="b">b</div><div>c</div></div>
              <div style="display:flex; flex-direction:column; height:40px"><div id="z" style="min-height:0">a</div><div style="min-height:0">b</div><div style="min-height:0">c</div></div>
              <div style="display:flex; flex-direction:column; height:40px"><div id="ratio" style="aspect-ratio:4; width:40px; min-height:0"><div style="height:30px"></div></div></div>
              <div id="block" style="aspect-ratio:4; width:40px; min-height:0"><div style="height:30px"></div></div>
              <div id="blockAuto" style="aspect-ratio:4; width:40px"><div style="height:30px"></div></div>
            </body>
            """, new Size(800, 600));

        Box.Box ById(string id) => FindBox(root, b => b.Element?.GetAttribute("id") == id)!;
        ById("a").Frame.Height.Should().BeApproximately(20, 0.5);
        ById("b").Frame.Y.Should().BeApproximately(20, 0.5);
        ById("z").Frame.Height.Should().BeApproximately(40 / 3d, 0.5);
        ById("ratio").Frame.Height.Should().BeApproximately(10, 0.5, "min-height:0 removes the content-based minimum of a ratio-sized item");
        ById("block").Frame.Height.Should().BeApproximately(10, 0.5);
        ById("blockAuto").Frame.Height.Should().BeApproximately(30, 0.5, "min-height:auto keeps the content-based minimum");
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-cross-item", section: "9.4")]
    public void Flex_container_item_keeps_its_final_line_breaks_after_a_min_content_measure()
    {
        // The wrapper's max-content probe lays the inner row out first; the
        // wrapper then shrinks and measures the button's min-content width.
        var root = Layout("""
            <body style="margin:0; font-size:16px; line-height:20px">
              <div style="display:flex; width:120px"><div><div style="display:flex"><div style="flex:none; width:100px; height:10px"></div><div style="display:flex; flex:0 0 auto"><span id="label" style="display:block">aa bb cc</span></div></div></div></div>
            </body>
            """, new Size(800, 600));

        var label = FindBox(root, b => b.Element?.GetAttribute("id") == "label")!;
        static IEnumerable<Box.Box> Descendants(Box.Box box) => box.Children.SelectMany(c => Descendants(c).Prepend(c));
        var lineTops = Descendants(label).OfType<TextBox>().SelectMany(t => t.Fragments).Select(f => f.Y).Distinct().ToList();
        lineTops.Should().HaveCount(1, "the label lays out at its final width on one line");
        label.Frame.Height.Should().BeApproximately(20, 0.5);
    }

    [TestMethod]
    [Spec("css-flexbox-1", "https://www.w3.org/TR/css-flexbox-1/#intrinsic-main-sizes", section: "9.9.1")]
    [DataRow("<div style='flex:1 1 100px'><div style='width:30px; height:10px'></div></div>", 30d)]
    [DataRow("<div style='flex:0 0 auto; width:70px; height:5px'></div><div style='flex:1 1 40px; width:10px; height:5px'></div>", 80d)]
    [DataRow("<div style='flex:0 1 10px'><div style='width:30px; height:10px'></div></div>", 30d)]
    [DataRow("<div style='flex:0 0 50px'><div style='width:30px; height:10px'></div></div><div><div style='width:30px; height:10px'></div></div>", 80d)]
    [DataRow("<div style='flex:1; max-width:12px'><div style='width:30px; height:10px'></div></div>", 12d)]
    public void Inline_flex_container_is_as_wide_as_its_items_max_content_contributions(string items, double expected)
    {
        // Chrome: a flex basis caps an item's max-content width only when the
        // item cannot grow and floors it only when the item cannot shrink; the
        // automatic minimum keeps a 10px basis from cutting 30px of content.
        var root = Layout($"""<body style="margin:0"><div style="width:400px"><div id="c" style="display:inline-flex">{items}</div></div></body>""", new Size(800, 600));

        FindBox(root, b => b.Element?.GetAttribute("id") == "c")!.Frame.Width.Should().BeApproximately(expected, 0.5);
    }

    [TestMethod]
    [Timeout(10_000)]
    public void Deeply_nested_auto_width_column_flex_containers_lay_out_in_linear_time()
    {
        // React Native for Web renders every view as an auto-width column flex
        // container, so its pages nest dozens of them.
        const int depth = 40;
        var open = string.Concat(Enumerable.Repeat("""<div style="display:flex; flex-direction:column">""", depth));
        var close = string.Concat(Enumerable.Repeat("</div>", depth));
        var root = Layout($"""<body style="margin:0">{open}<div id="leaf" style="width:50px; height:20px"></div>{close}</body>""", new Size(800, 600));

        var leaf = FindBox(root, b => b.Element?.Id == "leaf")!;
        leaf.Frame.Width.Should().BeApproximately(50, 0.5);
        leaf.Frame.Height.Should().BeApproximately(20, 0.5);
        leaf.Parent!.Frame.Width.Should().BeApproximately(800, 0.5);
        leaf.Parent.Frame.Height.Should().BeApproximately(20, 0.5);
    }

    // ---------- helpers ----------

    private static List<Box.Box> FlexChildren(Box.Box root)
    {
        var container = FindBox(root, b => b.Element?.GetAttribute("id") == "c")!;
        // The flex container's children are laid out in flex order; for
        // non-reverse cases visual order == paint order, so we sort by X (or
        // Y for column) when callers want geometric order. Tests below either
        // index by paint order or sort explicitly.
        return container.Children.OfType<BlockBox>().Cast<Box.Box>().ToList();
    }

    private static Box.Box? FindBox(Box.Box root, Func<Box.Box, bool> pred)
    {
        if (pred(root))
        {
            return root;
        }

        foreach (var child in root.Children)
        {
            var hit = FindBox(child, pred);
            if (hit is not null)
            {
                return hit;
            }
        }
        return null;
    }
}
