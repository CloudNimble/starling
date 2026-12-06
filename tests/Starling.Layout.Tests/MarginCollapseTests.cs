// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Html;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests;

/// <summary>CSS 2.2 §8.3.1 collapsing margins between a block and its first
/// and last in-flow children, and through empty blocks.</summary>
[TestClass]
public sealed class MarginCollapseTests
{
    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS22/box.html#collapsing-margins", section: "8.3.1")]
    [DataRow("", "<div class=c style='height:20px;margin-top:10px'></div>", 60d, 20d, 60d, 80d)]
    [DataRow("", "<div class=c style='height:20px;margin-bottom:40px'></div>", 60d, 20d, 60d, 120d)]
    [DataRow("margin-top:5px", "<div class=c style='height:20px;margin-top:42px'></div>", 72d, 20d, 72d, 92d)]
    [DataRow("", "<div><div class=c style='height:20px;margin-top:50px;margin-bottom:7px'></div></div>", 80d, 20d, 80d, 107d)]
    [DataRow("padding-top:1px", "<div class=c style='height:20px;margin-top:10px'></div>", 60d, 31d, 71d, 91d)]
    [DataRow("border-bottom:1px solid", "<div class=c style='height:20px;margin-bottom:10px'></div>", 60d, 31d, 60d, 91d)]
    [DataRow("overflow:hidden", "<div class=c style='height:20px;margin:10px 0'></div>", 60d, 40d, 70d, 100d)]
    [DataRow("overflow:clip", "<div class=c style='height:20px;margin:40px 0'></div>", 70d, 20d, 70d, 130d)]
    [DataRow("display:flow-root", "<div class=c style='height:20px;margin-top:10px'></div>", 60d, 30d, 70d, 90d)]
    [DataRow("height:40px", "<div class=c style='height:20px;margin-bottom:10px'></div>", 60d, 40d, 60d, 100d)]
    [DataRow("min-height:10px", "<div class=c style='height:20px;margin-bottom:50px'></div>", 60d, 20d, 60d, 130d)]
    [DataRow("", "<div class=c style='height:20px;margin-top:-8px'></div>", 52d, 20d, 52d, 72d)]
    [DataRow("", "<div style='margin:50px 0 4px'></div><div class=c style='height:20px;margin-top:6px'></div>", 80d, 20d, 80d, 100d)]
    [DataRow("", "text<div class=c style='height:20px;margin-top:10px'></div>", 60d, 50d, 90d, 110d)]
    [DataRow("display:flex", "<div class=c style='height:20px;width:20px;margin-top:40px'></div>", 60d, 60d, 100d, 120d)]
    [DataRow("", "<div class=c style='height:20px;margin-top:3px'></div><div style='position:absolute;margin-top:10px;height:5px;width:5px'></div>", 60d, 20d, 60d, 80d)]
    [DataRow("", "<div class=c style='margin:40px 0 50px'></div>", 80d, 0d, 80d, 80d)]
    [DataRow("margin-bottom:-10px", "<div class=c style='height:20px;margin-bottom:45px'></div>", 60d, 20d, 60d, 115d)]
    [DataRow("contain:layout", "<div class=c style='height:20px;margin-top:40px'></div>", 60d, 60d, 100d, 120d)]
    [DataRow("", "<div class=c style='height:20px;margin-top:-50px'></div>", 10d, 20d, 10d, 30d)]
    [DataRow("margin-bottom:50px", "<div class=c style='float:left;width:20px;height:20px;margin:10px 0'></div>", 60d, 0d, 70d, 80d)]
    public void Parent_and_child_margins_collapse_unless_the_parent_separates_them(string parentStyle, string content, double parentY, double parentHeight, double childY, double nextY)
    {
        // Chrome: each case sits in a flow-root container after a 30px box
        // with a 30px bottom margin. Y values are relative to the container.
        var root = new LayoutEngine(new StyleEngine(new CustomPropertyRegistry())).LayoutDocument(HtmlParser.Parse($"""
            <body style="margin:0; font:16px/20px Arial"><div id="k" style="display:flow-root; width:300px">
            <div style="height:30px; margin-bottom:30px"></div><div id="p" style="{parentStyle}">{content}</div><div id="next" style="height:10px"></div>
            </div></body>
            """), new Size(800, 600));

        var container = Top(Find(root, b => b.Element?.GetAttribute("id") == "k")!);
        var parent = Find(root, b => b.Element?.GetAttribute("id") == "p")!;
        Top(parent).Should().BeApproximately(container + parentY, 0.01, "the parent's position");
        parent.Frame.Height.Should().BeApproximately(parentHeight, 0.01, "the parent's height");
        Top(Find(root, b => b.Element?.GetAttribute("class") == "c")!).Should().BeApproximately(container + childY, 0.01, "the child's position");
        Top(Find(root, b => b.Element?.GetAttribute("id") == "next")!).Should().BeApproximately(container + nextY, 0.01, "the next sibling's position");
    }

    private static double Top(Box.Box box)
    {
        var y = box.Frame.Y;
        for (var p = box.Parent; p is not null; p = p.Parent)
        {
            y += p.Frame.Y + p.Border.Top + p.Padding.Top;
        }

        return y;
    }

    private static Box.Box? Find(Box.Box box, Func<Box.Box, bool> predicate)
    {
        if (predicate(box))
        {
            return box;
        }

        foreach (var child in box.Children)
        {
            if (Find(child, predicate) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }
}
