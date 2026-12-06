using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Spec;
using Starling.Css.PropertiesValues;
namespace Starling.Layout.Tests;

/// <summary>
/// Locks down the <c>min-*</c> / <c>max-*</c> clamps on block boxes. The width
/// clamp was once lost in a refactor. Its canonical regression page is justinjackson.ca/words.html,
/// which uses <c>body { max-width: 35em; margin: 2em auto; }</c>; without the
/// clamp it renders full-viewport-wide instead of in a narrow centered column.
/// </summary>
[TestClass]
public sealed class MaxWidthLayoutTests
{
    private static LayoutEngine NewEngine() => new(new StyleEngine(new CustomPropertyRegistry()));

    private static BlockBox Layout(string html, Size viewport)
        => NewEngine().LayoutDocument(HtmlParser.Parse(html), viewport);

    [TestMethod]
    public void Max_width_clamps_a_block_below_the_available_width()
    {
        var root = Layout(
            "<body style=\"margin:0\"><div style=\"max-width:200px\">x</div></body>",
            new Size(800, 600));

        var div = FindBox(root, "div")!;
        div.Frame.Width.Should().Be(200,
            "max-width clamps the auto-width down to 200px even though 800px is available");
    }

    [TestMethod]
    public void Max_width_none_lets_the_block_fill_its_container()
    {
        // `none` is the initial value; ResolveLength maps `none` to 0 and would
        // collapse the box if the clamp didn't intercept it.
        var root = Layout(
            "<body style=\"margin:0\"><div style=\"max-width:none\">x</div></body>",
            new Size(800, 600));

        var div = FindBox(root, "div")!;
        div.Frame.Width.Should().Be(800,
            "max-width: none must be a no-op, not a collapse-to-zero");
    }

    [TestMethod]
    public void Min_width_expands_a_block_narrower_than_the_minimum()
    {
        // Both width and max-width clamp this below the min-width floor; the
        // floor must win.
        var root = Layout(
            "<body style=\"margin:0\"><div style=\"width:100px; min-width:300px\">x</div></body>",
            new Size(800, 600));

        var div = FindBox(root, "div")!;
        div.Frame.Width.Should().Be(300,
            "min-width is the lower bound and overrides a smaller width");
    }

    [TestMethod]
    public void Max_width_in_em_resolves_to_pixels()
    {
        // 35em with the default 16px font-size = 560px. This is the
        // words.html case verbatim.
        var root = Layout(
            "<body style=\"margin:0\"><div style=\"max-width:35em\">x</div></body>",
            new Size(1200, 600));

        var div = FindBox(root, "div")!;
        div.Frame.Width.Should().Be(560,
            "35em at default 16px/em resolves to 560px");
    }

    [TestMethod]
    public void Auto_margins_center_a_max_width_clamped_block()
    {
        // The words.html / MDN article-body pattern: width is auto, max-width
        // clamps below the container, margin: auto centers the leftover slack.
        // CSS 2.1 §10.4 extends §10.3.3's auto-margin distribution to this
        // clamp case.
        var root = Layout(
            "<body style=\"margin:0\"><div style=\"max-width:200px; margin-left:auto; margin-right:auto\">x</div></body>",
            new Size(800, 600));

        var div = FindBox(root, "div")!;
        div.Frame.Width.Should().Be(200);
        // Slack = 800 - 200 = 600, split evenly into 300px on each side.
        div.Frame.X.Should().Be(300,
            "auto margins must distribute the 600px slack so the box centers at x=300");
    }

    [TestMethod]
    public void Single_auto_margin_absorbs_all_slack()
    {
        var root = Layout(
            "<body style=\"margin:0\"><div style=\"max-width:200px; margin-left:auto\">x</div></body>",
            new Size(800, 600));

        var div = FindBox(root, "div")!;
        div.Frame.Width.Should().Be(200);
        // One auto margin → it takes all the slack (600px), pinning the box
        // to the right edge.
        div.Frame.X.Should().Be(600,
            "a single auto margin absorbs all horizontal slack");
    }

    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#min-max-heights", section: "10.7")]
    [Spec("css-sizing-4", "https://drafts.csswg.org/css-sizing-4/#aspect-ratio-minimum", section: "5.2")]
    public void Min_and_max_height_clamp_an_in_flow_block()
    {
        var root = NewEngine().LayoutDocument(HtmlParser.Parse("""
            <body style="margin:0">
              <div id="min" style="min-height:68px"><div style="height:20px"></div></div>
              <div id="max" style="max-height:10px"><div style="height:20px"></div></div>
              <div id="clamp" style="height:100px; min-height:150px; max-height:120px"><div id="clampk" style="height:50%"></div></div>
              <div id="capped" style="height:100px; max-height:40px"><div id="cappedk" style="height:50%"></div></div>
              <div id="bb" style="box-sizing:border-box; min-height:68px; padding:10px; border:4px solid"><div style="height:5px"></div></div>
              <div id="bbmax" style="box-sizing:border-box; max-height:30px; padding:10px; border:4px solid"><div style="height:50px"></div></div>
              <div id="ar" style="width:100px; aspect-ratio:1; min-height:150px"></div>
              <div id="armax" style="width:100px; aspect-ratio:1; max-height:50px"></div>
              <div id="float" style="float:left; width:50px; min-height:40px"></div>
            </body>
            """), new Size(800, 600));

        ById(root, "min").Frame.Height.Should().Be(68);
        ById(root, "max").Frame.Height.Should().Be(10);
        ById(root, "clamp").Frame.Height.Should().Be(150, "min-height wins over max-height and height");
        ById(root, "clampk").Frame.Height.Should().Be(75, "children resolve percentages against the clamped height");
        ById(root, "capped").Frame.Height.Should().Be(40);
        ById(root, "cappedk").Frame.Height.Should().Be(20);
        ById(root, "bb").Frame.Height.Should().Be(68, "border-box min-height includes padding and border");
        ById(root, "bbmax").Frame.Height.Should().Be(30);
        ById(root, "ar").Frame.Height.Should().Be(150);
        ById(root, "armax").Frame.Height.Should().Be(50);
        ById(root, "float").Frame.Height.Should().Be(40);
    }

    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#min-max-heights", section: "10.7")]
    public void Percentage_min_and_max_height_need_a_definite_containing_block()
    {
        var root = NewEngine().LayoutDocument(HtmlParser.Parse("""
            <body style="margin:0">
              <div id="indefinite" style="min-height:50%; max-height:50%"><div style="height:20px"></div></div>
              <div style="height:200px">
                <div id="pmin" style="min-height:50%"><div id="pmink" style="height:50%"></div></div>
                <div id="pmax" style="max-height:25%"><div style="height:80px"></div></div>
              </div>
              <div id="minonly" style="min-height:100px"><div id="minonlyk" style="height:50%"><div style="height:5px"></div></div></div>
            </body>
            """), new Size(800, 600));

        ById(root, "indefinite").Frame.Height.Should().Be(20, "against an auto containing block min is 0 and max is none");
        ById(root, "pmin").Frame.Height.Should().Be(100);
        ById(root, "pmink").Frame.Height.Should().Be(0, "a min-height alone does not make the parent's height definite");
        ById(root, "pmax").Frame.Height.Should().Be(50);
        ById(root, "minonly").Frame.Height.Should().Be(100);
        ById(root, "minonlyk").Frame.Height.Should().Be(5);
    }

    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#min-max-heights", section: "10.7")]
    [Spec("css-grid-2", "https://www.w3.org/TR/css-grid-2/#algo-stretch", section: "12.8")]
    [Spec("css-flexbox-1", "https://drafts.csswg.org/css-flexbox-1/#algo-main-container", section: "9.2")]
    public void Min_and_max_height_size_grid_and_flex_containers()
    {
        var root = NewEngine().LayoutDocument(HtmlParser.Parse("""
            <body style="margin:0">
              <div id="g" style="display:grid; min-height:68px"><div id="gi"></div></div>
              <div id="gmax" style="display:grid; max-height:10px"><div style="height:20px"></div></div>
              <div id="gm" style="display:grid; min-height:100px"><div id="gmi" style="height:50%"></div></div>
              <div id="f" style="display:flex; height:20px; min-height:68px; align-items:center"><div id="fi" style="height:10px; width:5px"></div></div>
              <div id="fc" style="display:flex; flex-direction:column; max-height:30px"><div style="height:50px"></div><div id="fc2" style="height:50px"></div></div>
            </body>
            """), new Size(800, 600));

        ById(root, "g").Frame.Height.Should().Be(68);
        ById(root, "gi").Frame.Height.Should().Be(68, "the auto row stretches into the min-height");
        ById(root, "gmax").Frame.Height.Should().Be(10);
        ById(root, "gm").Frame.Height.Should().Be(100);
        ById(root, "gmi").Frame.Height.Should().Be(50, "a percentage height resolves against the grid area");
        ById(root, "f").Frame.Height.Should().Be(68, "min-height wins over a definite height");
        ById(root, "fi").Frame.Y.Should().Be(29, "items align in the clamped height");
        ById(root, "fc").Frame.Height.Should().Be(30);
        ById(root, "fc2").Frame.Height.Should().Be(15, "the column's items shrink into its max-height");
    }

    private static Box.Box ById(Box.Box root, string id)
        => FindBoxById(root, id) ?? throw new InvalidOperationException($"no box #{id}");

    private static Box.Box? FindBoxById(Box.Box root, string id)
    {
        if (root.Element?.GetAttribute("id") == id)
        {
            return root;
        }

        foreach (var child in root.Children)
        {
            if (FindBoxById(child, id) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    private static Box.Box? FindBox(Box.Box root, string localName)
    {
        if (root.Element?.LocalName == localName)
        {
            return root;
        }

        foreach (var child in root.Children)
        {
            var hit = FindBox(child, localName);
            if (hit is not null)
            {
                return hit;
            }
        }
        return null;
    }
}
