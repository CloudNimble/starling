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
/// CSS 2.1 §9.4.2: a line box with no text, no preserved white space, no
/// inline element with non-zero margins, padding or borders, and no other
/// in-flow content is treated as zero-height. github.com's "Skip to content"
/// link is an absolutely positioned box surrounded by collapsible white space.
/// </summary>
[TestClass]
[Spec("css2", "https://www.w3.org/TR/CSS21/visuren.html#inline-formatting", section: "9.4.2")]
public sealed class EmptyLineBoxTests
{
    private const double Line = 16 * 1.2;

    private static BlockBox Layout(string body)
        => new LayoutEngine(new StyleEngine(new CustomPropertyRegistry()), DefaultTextMeasurer.Instance).LayoutDocument(
            HtmlParser.Parse($"<!doctype html><body style=\"margin:0; font-size:16px\">{body}</body>"),
            new Size(800, 600));

    [SpecFact]
    public void White_space_around_an_absolutely_positioned_box_takes_no_line()
    {
        var root = Layout("<section id=s>\n  <a style=\"position:absolute\">Skip</a>\n  <div>Next block</div>\n</section>");

        Find(root, "s").Frame.Height.Should().Be(Line);
    }

    [SpecFact]
    public void An_empty_block_inside_an_inline_takes_no_line()
    {
        var root = Layout("<section id=s>\n  <x-partial><div></div></x-partial>\n  <div>Next block</div>\n</section>");

        Find(root, "s").Frame.Height.Should().Be(Line);
    }

    [SpecFact]
    public void Preserved_white_space_and_non_breaking_spaces_still_take_a_line()
    {
        var root = Layout("""
            <div id=pre style="white-space:pre"> </div>
            <div id=nbsp>&nbsp;</div>
            <div id=plain> </div>
            """);

        Find(root, "pre").Frame.Height.Should().Be(Line);
        Find(root, "nbsp").Frame.Height.Should().Be(Line);
        Find(root, "plain").Frame.Height.Should().Be(0);
    }

    private static Box.Box Find(Box.Box box, string id)
        => TryFind(box, id) ?? throw new InvalidOperationException($"no box #{id}");

    private static Box.Box? TryFind(Box.Box box, string id)
    {
        if (box.Element?.Id == id)
        {
            return box;
        }

        foreach (var child in box.Children)
        {
            if (TryFind(child, id) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }
}
