// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests;

/// <summary>Multi-line layout of <c>&lt;textarea&gt;</c>: its value as a block of
/// <c>pre-wrap</c> text, its <c>rows</c>/<c>cols</c> size and its scrolling.</summary>
[TestClass]
public sealed class TextareaLayoutTests
{
    // The default measurer gives 0.52em to a lowercase letter and 1.2em to a normal line.
    private const string Font = "font:10px monospace;line-height:12px;padding:0;border:0";

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-textarea-element-2", section: "15.5.16")]
    [Spec("css-text-3", "https://www.w3.org/TR/css-text-3/#white-space-property", section: "3")]
    [DataRow("")]
    [DataRow("display:block;")]
    [DataRow("float:left;")]
    public void Hard_line_breaks_start_new_lines(string display)
    {
        var (textarea, lines) = LayOut($"<textarea style=\"{display}{Font}\">one\ntwo  three\nfour</textarea>");

        lines.Should().Equal("one", "two  three", "four");
        textarea.Frame.Height.Should().Be(24, "rows defaults to 2 lines of 12px");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-textarea-element-2", section: "15.5.16")]
    public void Trailing_newline_shows_an_empty_last_line()
    {
        var (textarea, _) = LayOut($"<textarea style=\"{Font}\">a\nb\n</textarea>");

        LineTops(textarea).Should().Equal(0, 12, 24);
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-textarea-element-2", section: "15.5.16")]
    [Spec("css-text-3", "https://www.w3.org/TR/css-text-3/#overflow-wrap-property", section: "5.5")]
    public void Long_values_soft_wrap_and_break_long_words()
    {
        // 10 columns of the 5.5px digit width: 55px wide; "abcd " is 23.6px.
        var (textarea, lines) = LayOut($"<textarea cols=10 style=\"{Font}\">abcd abcd abcd\nmmmmmmmmmmmmmmmmmmmm</textarea>");

        textarea.Frame.Width.Should().Be(55);
        lines.Should().Equal("abcd abcd ", "abcd", "mmmmmm", "mmmmmm", "mmmmmm", "mm");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-textarea-element-2", section: "15.5.16")]
    public void Wrap_off_keeps_each_line_whole()
    {
        var (_, lines) = LayOut($"<textarea cols=4 wrap=off style=\"{Font}\">abcd abcd abcd\nx</textarea>");

        lines.Should().Equal("abcd abcd abcd", "x");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-textarea-element-2", section: "15.5.16")]
    public void Author_white_space_overrides_wrap_off()
    {
        var (_, lines) = LayOut($"<textarea cols=10 wrap=off style=\"{Font};white-space:pre-wrap\">abcd abcd abcd</textarea>");

        lines.Should().Equal("abcd abcd ", "abcd");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-textarea-element-2", section: "15.5.16")]
    [DataRow("rows=5 cols=8", 44, 60)]
    [DataRow("rows=1 cols=1", 5.5, 12)]
    [DataRow("rows=0 cols=-3", 110, 24)]
    [DataRow("rows=3 style=\"width:30px;height:40px\"", 30, 40)]
    public void Rows_and_cols_size_the_box_unless_css_sets_it(string attributes, double width, double height)
    {
        var html = attributes.Contains("style", StringComparison.Ordinal)
            ? $"<textarea {attributes.Replace("style=\"", $"style=\"{Font};", StringComparison.Ordinal)}></textarea>"
            : $"<textarea {attributes} style=\"{Font}\"></textarea>";
        var (textarea, _) = LayOut(html);

        textarea.Frame.Width.Should().Be(width);
        textarea.Frame.Height.Should().Be(height);
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-textarea-element-2", section: "15.5.16")]
    public void Placeholder_lays_out_on_its_own_lines()
    {
        var (_, lines) = LayOut($"<textarea placeholder=\"first&#10;second\" style=\"{Font}\"></textarea>");

        lines.Should().Equal("first", "second");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-input-element-as-a-text-entry-widget", section: "15.5.15")]
    [DataRow("")]
    [DataRow("display:block;")]
    public void Single_line_inputs_keep_the_white_space_of_their_value(string display)
    {
        var document = HtmlParser.Parse($"<body style=\"margin:0\"><input style=\"{display}{Font}\" value=\" a   b \"></body>");
        var root = new LayoutEngine(new StyleEngine(new CustomPropertyRegistry())).LayoutDocument(document, new Size(800, 600));
        var input = Find(root, "input") ?? throw new InvalidOperationException("No input box.");

        LineTexts(input).Should().Equal(" a   b ");
    }

    private static (Box.Box Textarea, IReadOnlyList<string> Lines) LayOut(string body)
    {
        var document = HtmlParser.Parse($"<body style=\"margin:0\">{body}</body>");
        var root = new LayoutEngine(new StyleEngine(new CustomPropertyRegistry())).LayoutDocument(document, new Size(800, 600));
        var textarea = Find(root, "textarea") ?? throw new InvalidOperationException("No textarea box.");
        return (textarea, LineTexts(textarea));
    }

    private static List<string> LineTexts(Box.Box textarea)
        => Fragments(textarea)
            .GroupBy(f => f.Y)
            .OrderBy(g => g.Key)
            .Select(g => string.Concat(g.OrderBy(f => f.X).Select(f => f.Text)))
            .ToList();

    private static List<double> LineTops(Box.Box textarea)
        => Fragments(textarea).Select(f => f.Y).Distinct().Order().ToList();

    private static IEnumerable<TextFragment> Fragments(Box.Box box)
    {
        foreach (var child in box.Children)
        {
            if (child is TextBox text)
            {
                foreach (var fragment in text.Fragments)
                {
                    yield return fragment;
                }
            }
            else
            {
                foreach (var fragment in Fragments(child))
                {
                    yield return fragment with { Y = fragment.Y + child.Frame.Y };
                }
            }
        }
    }

    private static Box.Box? Find(Box.Box root, string localName)
    {
        if (root.Element?.LocalName == localName)
        {
            return root;
        }

        foreach (var child in root.Children)
        {
            if (Find(child, localName) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }
}
