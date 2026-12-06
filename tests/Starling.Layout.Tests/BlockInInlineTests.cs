// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Layout.Text;
using Starling.Spec;
using Starling.Css.PropertiesValues;
namespace Starling.Layout.Tests;

/// <summary>
/// CSS 2.1 §9.2.1.1: when an inline box contains an in-flow block-level box,
/// the inline box is broken around it. The block lays out as a block in the
/// containing block, and the line boxes before and after it sit in anonymous
/// blocks. github.com wraps its header and footer in an inline custom element,
/// so without the split they get a 0x0 frame.
/// </summary>
[TestClass]
[Spec("css2", "https://www.w3.org/TR/CSS21/visuren.html#anonymous-block-level", section: "9.2.1.1")]
public sealed class BlockInInlineTests
{
    private const double Line = 16 * 1.2;

    private static BlockBox Layout(string body, double width = 800)
        => new LayoutEngine(new StyleEngine(new CustomPropertyRegistry()), DefaultTextMeasurer.Instance).LayoutDocument(
            HtmlParser.Parse($"<!doctype html><body style=\"margin:0; font-size:16px\">{body}</body>"),
            new Size(width, 600));

    [SpecFact]
    public void Block_inside_a_span_takes_the_containing_block_width()
    {
        var root = Layout("<span><div id=d style=\"padding:8px\">Block inside span</div></span><p id=after style=\"margin:0\">After</p>");

        var d = Find(root, "d");
        Abs(d).Should().Be(new Rect(0, 0, 800, Line + 16));
        Abs(Find(root, "after")).Y.Should().Be(Line + 16, "no empty line box precedes or follows the block");
    }

    [SpecFact]
    public void Flex_bar_inside_an_inline_custom_element_spreads_its_items()
    {
        // The github.com header: <react-partial> is an unknown element, so it is inline.
        var root = Layout("""
            <react-partial><div><header><div id=bar style="display:flex; justify-content:space-between; padding:8px">
            <span>Left</span><span id=right>Right</span></div></header></div></react-partial>
            """);

        Abs(Find(root, "bar")).Width.Should().Be(800);
        var right = Find(root, "right");
        (Abs(right).X + right.Frame.Width).Should().BeApproximately(792, 0.01);
    }

    [SpecFact]
    public void Text_before_and_after_the_block_takes_lines_above_and_below_it()
    {
        var root = Layout("<span id=s>before<div id=d style=\"height:30px\"></div>after</span>");

        Abs(Find(root, "d")).Should().Be(new Rect(0, Line, 800, 30));
        TextY(root, "before").Should().Be(0);
        TextY(root, "after").Should().Be(Line + 30);
        root.Frame.Height.Should().Be(Line + 30 + Line);
        // The text after the block still belongs to a piece of the span, so the
        // span's own style keeps applying to it.
        AncestorElementIds(TextBoxOf(root, "after")).Should().Contain("s");
    }

    [SpecFact]
    public void Nested_inlines_split_at_every_level()
    {
        var root = Layout("<span id=outer>a<em id=inner>b<div id=d style=\"height:30px\"></div>c</em>d</span>");

        Abs(Find(root, "d")).Should().Be(new Rect(0, Line, 800, 30));
        TextY(root, "a").Should().Be(0);
        TextY(root, "b").Should().Be(0);
        TextY(root, "c").Should().Be(Line + 30);
        TextY(root, "d").Should().Be(Line + 30);
        AncestorElementIds(TextBoxOf(root, "c")).Should().Contain(["inner", "outer"]);
        AncestorElementIds(TextBoxOf(root, "d")).Should().Contain("outer").And.NotContain("inner");
    }

    [SpecFact]
    public void Several_blocks_in_one_inline_stack_with_the_text_between_them()
    {
        var root = Layout("<span><div id=d1 style=\"height:10px\"></div>mid<div id=d2 style=\"height:20px\"></div></span><div id=after style=\"height:5px\"></div>");

        Abs(Find(root, "d1")).Should().Be(new Rect(0, 0, 800, 10));
        TextY(root, "mid").Should().Be(10);
        Abs(Find(root, "d2")).Should().Be(new Rect(0, 10 + Line, 800, 20));
        Abs(Find(root, "after")).Y.Should().Be(30 + Line);
    }

    [SpecFact]
    public void White_space_around_a_block_child_adds_no_line()
    {
        var root = Layout("<span id=s>\n  <div id=d style=\"margin:10px 0; height:10px\"></div>\n</span><div id=after style=\"margin-top:20px; height:10px\"></div>");

        Abs(Find(root, "d")).Y.Should().Be(10);
        Abs(Find(root, "after")).Y.Should().Be(40, "the 10px and 20px margins collapse to 20px with nothing between them");
        Find(root, "s").Should().NotBeNull("the inline keeps a box, so geometry reads can find its element");
    }

    [SpecFact]
    public void Floats_and_absolutely_positioned_blocks_do_not_split_the_inline()
    {
        var root = Layout("""
            <div><span>a<div style="position:absolute; top:100px">abs</div>b</span></div>
            <div><span>c<div style="float:right; width:50px">flt</div>d</span></div>
            """);

        TextY(root, "b").Should().Be(TextY(root, "a"));
        TextY(root, "d").Should().Be(TextY(root, "c"));
        TextY(root, "c").Should().Be(Line);
    }

    [SpecFact]
    public void Block_inside_an_inline_inside_an_inline_block_splits_inside_the_inline_block()
    {
        var root = Layout("<span id=ib style=\"display:inline-block; width:200px\">a<span><div id=d style=\"height:10px\"></div></span>b</span>");

        Abs(Find(root, "d")).Should().Be(new Rect(0, Line, 200, 10));
        TextY(root, "b").Should().Be(Line + 10);
    }

    private static Box.Box Find(Box.Box root, string id)
        => FindBox(root, b => b.Element?.Id == id) ?? throw new InvalidOperationException($"no box #{id}");

    private static TextBox TextBoxOf(Box.Box root, string text)
        => (TextBox?)FindBox(root, b => b is TextBox t && t.Text == text) ?? throw new InvalidOperationException($"no text {text}");

    private static Box.Box? FindBox(Box.Box root, Func<Box.Box, bool> pred)
    {
        if (pred(root))
        {
            return root;
        }

        foreach (var child in root.Children)
        {
            if (FindBox(child, pred) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    private static List<string> AncestorElementIds(Box.Box box)
    {
        var ids = new List<string>();
        for (var b = box.Parent; b is not null; b = b.Parent)
        {
            if (b.Element?.Id is { Length: > 0 } id)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    // Document-space border box, the same origin walk as getBoundingClientRect.
    private static Rect Abs(Box.Box box)
    {
        double x = box.Frame.X, y = box.Frame.Y;
        for (var p = box.Parent; p is not null; p = p.Parent)
        {
            x += p.Frame.X + p.Border.Left + p.Padding.Left;
            y += p.Frame.Y + p.Border.Top + p.Padding.Top;
        }

        return new Rect(x, y, box.Frame.Width, box.Frame.Height);
    }

    // Text fragments are relative to the content box of the block that holds the line.
    private static double TextY(Box.Box root, string text)
    {
        var tb = TextBoxOf(root, text);
        tb.Fragments.Should().NotBeEmpty($"\"{text}\" must be laid out");
        Box.Box block = tb;
        while (block.Kind is not (BoxKind.BlockContainer or BoxKind.AnonymousBlock))
        {
            block = block.Parent!;
        }

        var origin = Abs(block);
        return origin.Y + block.Border.Top + block.Padding.Top + tb.Fragments[0].Y;
    }
}
