using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Css.Cascade;
using Starling.Dom;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Layout.Text;
using Starling.Layout.Tree;
using Starling.Spec;
using Starling.Css.PropertiesValues;
namespace Starling.Layout.Tests;

/// <summary>
/// CSS 2.2 §10.8.1 — when the used <c>line-height</c> exceeds the font's
/// content area, the difference ("leading") is split half above and half below
/// the glyphs. The alphabetic baseline therefore sits at half-leading + ascent
/// from the top of the line box, vertically centring the text. A regression
/// here pinned text to the top of the line box, so pills, buttons, and search
/// fields (all inheriting <c>line-height: 1.6</c>) rendered visibly too high.
/// </summary>
[TestClass]
public sealed class LineHeightLeadingTests
{
    // DefaultTextMeasurer: ascent = 0.8em, content area (NormalLineHeight) = 1.2em.
    private const double Ascent = 0.8;
    private const double ContentArea = 1.2;

    private static BlockBox Layout(string html, Size viewport)
        => new LayoutEngine(new StyleEngine(new CustomPropertyRegistry()), DefaultTextMeasurer.Instance)
            .LayoutDocument(HtmlParser.Parse(html), viewport);

    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#leading", section: "10.8.1")]
    public void Extra_line_height_is_split_half_above_and_below_the_glyphs()
    {
        const double fontSize = 20;
        const double lineHeight = 40; // > content area (24) → 16px of leading

        var root = Layout(
            $"""<body style="margin:0"><p style="font-size:{fontSize}px; line-height:{lineHeight}px">hi</p></body>""",
            new Size(400, 300));

        var frag = FirstFragment(root);
        frag.Height.Should().BeApproximately(lineHeight, 0.5);

        // baseline = half-leading + ascent = (40 - 24)/2 + 16 = 24.
        var expectedBaseline = (lineHeight - ContentArea * fontSize) / 2 + Ascent * fontSize;
        frag.Baseline.Should().BeApproximately(expectedBaseline, 0.5);

        // The glyph box (ascent above baseline, descent below) is centred: the
        // gap above the ascent equals the gap below the descent.
        var descent = (ContentArea - Ascent) * fontSize;
        var gapAbove = frag.Baseline - Ascent * fontSize;
        var gapBelow = frag.Height - (frag.Baseline + descent);
        gapAbove.Should().BeApproximately(gapBelow, 0.5);
        gapAbove.Should().BeApproximately(8, 0.5);
    }

    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#leading", section: "10.8.1")]
    public void Normal_line_height_keeps_the_baseline_at_the_ascent()
    {
        const double fontSize = 20;

        var root = Layout(
            $"""<body style="margin:0"><p style="font-size:{fontSize}px; line-height:normal">hi</p></body>""",
            new Size(400, 300));

        var frag = FirstFragment(root);
        // No extra leading → baseline stays at the ascent (0.8em).
        frag.Baseline.Should().BeApproximately(Ascent * fontSize, 0.5);
    }

    // A 16px/24px line: the strut's baseline is floor(2.4) (half-leading) +
    // 12.8 (ascent) = 14.8 below the line top, and 9.2 above its bottom.
    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#propdef-vertical-align", section: "10.8.1")]
    [DataRow("display:inline-block;width:30px;height:30px", "", 0, 39.2, 30, DisplayName = "empty inline-block: bottom margin edge on the baseline")]
    [DataRow("display:inline-block;height:40px", "ib", 0, 40, 14.8, DisplayName = "inline-block: baseline of its last line box")]
    [DataRow("display:inline-block;height:40px;overflow:hidden", "ib", 0, 49.2, 40, DisplayName = "overflow:hidden inline-block: bottom margin edge")]
    [DataRow("display:inline-flex;height:40px", "fl", 0, 40, 14.8, DisplayName = "inline-flex: first baseline")]
    [DataRow("display:inline-flex;height:24px", "<i style=\"display:block;width:10px;height:18px;margin-top:3px\"></i>", 0, 30.2, 21, DisplayName = "inline-flex without text: first item's bottom border edge")]
    [DataRow("display:inline-block;height:30px;width:30px;vertical-align:top", "", 0, 30, 14.8, DisplayName = "top")]
    [DataRow("display:inline-block;height:30px;width:30px;vertical-align:bottom", "", 0, 30, 20.8, DisplayName = "bottom")]
    [DataRow("display:inline-block;height:30px;width:30px;vertical-align:middle", "", 0, 30, 19, DisplayName = "middle")]
    [DataRow("display:inline-block;height:30px;width:30px;vertical-align:text-top", "", 2, 32, 14.8, DisplayName = "text-top")]
    [DataRow("display:inline-block;height:30px;width:30px;vertical-align:text-bottom", "", 0, 32.8, 23.6, DisplayName = "text-bottom")]
    [DataRow("display:inline-block;height:30px;width:30px;vertical-align:5px", "", 0, 44.2, 35, DisplayName = "raised 5px")]
    [DataRow("display:inline-block;height:30px;width:30px;vertical-align:-5px", "", 0, 34.2, 25, DisplayName = "lowered 5px")]
    [DataRow("display:inline-block;padding:6px 4px;border:2px solid;margin:3px 0", "pad", 3, 46, 25.8, DisplayName = "padding, border and margin")]
    [DataRow("display:inline-block;width:30px;height:10px", "", 4.8, 24, 14.8, DisplayName = "short inline-block inside the strut")]
    public void Atomic_inline_aligns_by_vertical_align(string style, string content, double itemTop, double lineHeight, double textBaseline)
    {
        var root = Layout(
            $"""<body style="margin:0;font:16px/24px serif"><div id=d>x<span id=i style="{style}">{content}</span>y</div></body>""",
            new Size(400, 300));

        var div = FindById(root, "d");
        FindById(root, "i").Frame.Y.Should().BeApproximately(itemTop, 0.01);
        div.Frame.Height.Should().BeApproximately(lineHeight, 0.01);
        var x = FirstFragment(div);
        (x.Y + x.Baseline).Should().BeApproximately(textBaseline, 0.01);
    }

    // At 20px the ascent is 16 and the content area 24. Chrome puts the
    // whole-pixel floor of the half-leading above the glyphs, the rest below.
    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#leading", section: "10.8.1")]
    [DataRow(45d, 26d, DisplayName = "odd leading: 10.5 above becomes 10")]
    [DataRow(15d, 11d, DisplayName = "negative leading: -4.5 above becomes -5")]
    public void Half_leading_above_the_glyphs_is_floored_to_a_whole_pixel(double lineHeight, double baseline)
    {
        var root = Layout(
            $"""<body style="margin:0"><p style="margin:0;font-size:20px;line-height:{lineHeight}px">hi</p></body>""",
            new Size(400, 300));

        FirstFragment(root).Baseline.Should().Be(baseline);
    }

    // The 16px/24px strut baseline is 12.8 + floor(2.4) = 14.8 and its descent
    // 9.2. A 16px control's text line is 19.2 tall with its baseline 12.8
    // below its top, centred in the content box (HTML §15.5.15).
    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-input-element-as-a-text-entry-widget", section: "15.5.15")]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#propdef-vertical-align", section: "10.8.1")]
    [DataRow("""<input id=i value=H style="font:16px serif;height:40px;border:0;padding:0;margin:0">""", 0, 40, 23.2, DisplayName = "input with a height: text centred, baseline on it")]
    [DataRow("""<input id=i style="font:16px serif;height:40px;border:0;padding:0;margin:0">""", 0, 40, 23.2, DisplayName = "empty input: the baseline of the empty line")]
    [DataRow("""<input id=i placeholder=H style="font:16px serif;height:40px;border:0;padding:0;margin:0">""", 0, 40, 23.2, DisplayName = "placeholder")]
    [DataRow("""<input id=i value=H style="font:16px serif;border:0;padding:0;margin:0">""", 2, 24, 14.8, DisplayName = "input without a height")]
    [DataRow("""<input id=i value=H style="font:16px/40px serif;border:0;padding:0;margin:0">""", 0, 40, 22.8, DisplayName = "input line-height: baseline of its 40px line")]
    [DataRow("""<input id=i value=H style="font:16px serif;height:30px;padding:6px 0;border:3px solid;margin:0">""", 0, 48, 27.2, DisplayName = "input padding and border")]
    [DataRow("""<select id=i style="font:16px serif;height:40px;border:0;padding:0;margin:0;box-sizing:content-box"><option>H</select>""", 0, 40, 23.2, DisplayName = "select with a height")]
    [DataRow("""<textarea id=i style="font:16px serif;height:20px;border:0;padding:0;margin:0">H</textarea>""", 0, 29.2, 20, DisplayName = "textarea: bottom margin edge")]
    public void Form_control_sits_on_the_baseline_of_its_text_line(string control, double controlTop, double lineHeight, double textBaseline)
    {
        var root = Layout(
            $"""<body style="margin:0;font:16px/24px serif"><div id=d>{control}x</div></body>""",
            new Size(400, 300));

        FindById(root, "i").Frame.Y.Should().BeApproximately(controlTop, 0.01);
        FindById(root, "d").Frame.Height.Should().BeApproximately(lineHeight, 0.01);
        var x = FragmentOf(FindById(root, "d"), "x");
        (x.Y + x.Baseline).Should().BeApproximately(textBaseline, 0.01, "the line's text sits on the shared baseline");
    }

    // A 40px content box centres the 19.2px text line: top 10.4, baseline
    // 10.4 + 12.8 = 23.2 below the content top.
    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-input-element-as-a-text-entry-widget", section: "15.5.15")]
    [DataRow("value=H", DisplayName = "value")]
    [DataRow("placeholder=H", DisplayName = "placeholder")]
    public void Inline_input_centres_its_text_in_its_height(string attribute)
    {
        var root = Layout(
            $"""<body style="margin:0"><input id=i {attribute} style="font:16px serif;height:40px;border:0;padding:0;margin:0"></body>""",
            new Size(400, 300));

        var text = FragmentOf(FindById(root, "i"), "H");
        text.Y.Should().BeApproximately(10.4, 0.01);
        (text.Y + text.Baseline).Should().BeApproximately(23.2, 0.01);
    }

    [TestMethod]
    [Spec("css2", "https://www.w3.org/TR/CSS21/visudet.html#line-height", section: "10.8")]
    public void Replaced_inline_sits_on_the_baseline_and_later_lines_follow_the_taller_line()
    {
        var engine = new LayoutEngine(new StyleEngine(new CustomPropertyRegistry()), DefaultTextMeasurer.Instance, new SquareImages());
        var root = engine.LayoutDocument(
            HtmlParser.Parse("""<body style="margin:0;font:16px/24px serif"><div id=d>x<img id=i src=a.png>y<br><b id=z>z</b></div></body>"""),
            new Size(400, 300));

        FindById(root, "i").Frame.Y.Should().BeApproximately(0, 0.01);
        var x = FirstFragment(FindById(root, "d"));
        (x.Y + x.Baseline).Should().BeApproximately(30, 0.01, "the image's bottom edge is on the baseline");
        FirstFragment(FindById(root, "z")).Y.Should().BeApproximately(39.2, 0.01, "the first line is 39.2 tall");
        FindById(root, "d").Frame.Height.Should().BeApproximately(63.2, 0.01);
    }

    private sealed class SquareImages : IImageResolver
    {
        public bool TryResolveUrl(string url, out ImageSource image)
        {
            image = null!;
            return false;
        }

        public bool TryResolve(Element element, out ResolvedImage image)
        {
            image = new ResolvedImage(NaturalSize.Of(30, 30), DecodedImage.CreatePooled(30, 30, span => span.Fill(0xff)));
            return true;
        }
    }

    private static Box.Box FindById(Box.Box box, string id)
        => TryFindById(box, id) ?? throw new InvalidOperationException($"No box #{id}");

    private static Box.Box? TryFindById(Box.Box box, string id)
    {
        if (box.Element?.GetAttribute("id") == id)
        {
            return box;
        }

        foreach (var c in box.Children)
        {
            if (TryFindById(c, id) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    private static TextFragment FragmentOf(Box.Box box, string text)
        => FindTextBox(box, text)?.Fragments[0] ?? throw new InvalidOperationException($"No text \"{text}\"");

    private static TextBox? FindTextBox(Box.Box box, string text)
    {
        if (box is TextBox { Fragments.Count: > 0 } tb && tb.Text == text)
        {
            return tb;
        }

        foreach (var c in box.Children)
        {
            if (FindTextBox(c, text) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    private static TextFragment FirstFragment(Box.Box root)
    {
        var tb = FindText(root)!;
        tb.Fragments.Should().NotBeEmpty();
        return tb.Fragments[0];
    }

    private static TextBox? FindText(Box.Box box)
    {
        if (box is TextBox { Fragments.Count: > 0 } tb)
        {
            return tb;
        }

        foreach (var c in box.Children)
        {
            if (FindText(c) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }
}
