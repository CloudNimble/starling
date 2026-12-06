// SPDX-License-Identifier: Apache-2.0
using System.Text;
using BenchmarkDotNet.Attributes;
using Starling.Bench.Replay;
using Starling.Css.Cascade;
using Starling.Dom;
using Starling.Html;
using Starling.Layout;
using Starling.Layout.Text;
using Starling.Css.PropertiesValues;

namespace Starling.Bench;

// Typing one character into a 10,000-line textarea, then laying the page out
// again the way PageSession does after a key press. Each line between line feeds
// is laid out on its own and cached on the control, so only the edited line is
// shaped again.
[MemoryDiagnoser]
public class TextareaTypingBench
{
    private const int Lines = 10_000;
    private static readonly Size Viewport = new(1024, 768);
    private readonly ITextMeasurer _measurer = DefaultTextMeasurer.Instance;

    private Document _doc = null!;
    private Element _textarea = null!;
    private StyleEngine _style = null!;
    private string _value = null!;
    private int _frame;

    [GlobalSetup]
    public void Setup()
    {
        (_doc, _textarea, _value) = Build();
        _style = new StyleEngine(new CustomPropertyRegistry());
        new LayoutEngine(_style, _measurer).LayoutDocument(_doc, Viewport);
        RequireOneLineReshaped();
    }

    private static (Document Doc, Element Textarea, string Value) Build()
    {
        var value = new StringBuilder();
        for (var i = 0; i < Lines; i++)
        {
            value.Append("line ").Append(i).Append(" of the textarea with some words to wrap\n");
        }

        var doc = HtmlParser.Parse("<!doctype html><textarea id=t cols=40 rows=20></textarea>");
        var textarea = doc.GetElementById("t")!;
        HtmlFormControls.SetValue(textarea, value.ToString());
        return (doc, textarea, HtmlFormControls.Value(textarea));
    }

    // Fails the run when typing one character shapes more than a few lines' text.
    private void RequireOneLineReshaped()
    {
        var (doc, textarea, value) = Build();
        var measurer = new CountingTextMeasurer(_measurer);
        new LayoutEngine(_style, measurer).LayoutDocument(doc, Viewport);
        var full = measurer.TakeFrameSnapshot();

        HtmlFormControls.SetValue(textarea, value.Insert(value.Length / 2, "x"));
        new LayoutEngine(_style, measurer).LayoutDocument(doc, Viewport);
        var typed = measurer.TakeFrameSnapshot();

        var fullCalls = full.MeasureWidthCalls + full.ShapeCalls;
        var typedCalls = typed.MeasureWidthCalls + typed.ShapeCalls;
        Console.WriteLine($"// textarea of {Lines} lines: full layout {fullCalls} measurements, after typing {typedCalls}");
        if (typedCalls > 100)
        {
            throw new InvalidOperationException(
                $"Typing one character made {typedCalls} text measurements; the first layout made {fullCalls}.");
        }
    }

    [Benchmark]
    public double TypeCharacter_Relayout()
    {
        var middle = _value.Length / 2;
        HtmlFormControls.SetValue(_textarea, (_frame++ & 1) == 0 ? _value.Insert(middle, "x") : _value);
        return new LayoutEngine(_style, _measurer).LayoutDocument(_doc, Viewport).Frame.Height;
    }
}
