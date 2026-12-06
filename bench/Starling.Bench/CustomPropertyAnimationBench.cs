// SPDX-License-Identifier: Apache-2.0
using System.Text;
using BenchmarkDotNet.Attributes;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.PropertiesValues;
using Starling.Dom;
using Starling.Html;
using Starling.Layout;
using Starling.Layout.Box;
using Starling.Layout.Incremental;
using Starling.Layout.Text;
using Starling.Paint.DisplayList;

namespace Starling.Bench;

// One animation frame of a page whose registered custom properties animate:
// tick the clock, relayout, and build or patch the display list with every
// box's style sampled for the frame, as the live frame loop paints.
//   * Angle — 1,000 elements each animate a non-inherited <angle> that their
//     own transform reads.
//   * InheritedColor — the root animates an inherited <color> that 1,000
//     descendants read through color.
//   * Transform — the reference: 1,000 elements animate transform itself.
[MemoryDiagnoser]
public class CustomPropertyAnimationBench
{
    public enum Case { Angle, InheritedColor, Transform }

    [Params(Case.Angle, Case.InheritedColor, Case.Transform)]
    public Case Shape;

    private const int Elements = 1000;
    private const double FrameMs = 1000.0 / 60.0;
    private static readonly Size Viewport = new(1024, 768);

    private Document _doc = null!;
    private StyleEngine _style = null!;
    private LayoutSession _session = null!;
    private Func<Box, ComputedStyle?> _frameStyle = null!;
    private RetainedDisplayList _displayList = null!;
    private double _clock;

    [GlobalSetup]
    public void Setup()
    {
        var css = Shape switch
        {
            Case.Angle => """
              @property --angle { syntax: "<angle>"; inherits: false; initial-value: 0deg; }
              @keyframes spin { to { --angle: 360deg } }
              div { width: 10px; height: 10px; display: inline-block; background: #08f;
                    animation: spin 1s linear infinite; transform: rotate(var(--angle)) }
              """,
            Case.InheritedColor => """
              @property --c { syntax: "<color>"; inherits: true; initial-value: black; }
              @keyframes hue { from { --c: red } to { --c: blue } }
              html { animation: hue 1s linear infinite alternate }
              div { width: 10px; height: 10px; display: inline-block; color: var(--c) }
              """,
            _ => """
              @keyframes spin { to { transform: rotate(360deg) } }
              div { width: 10px; height: 10px; display: inline-block; background: #08f;
                    animation: spin 1s linear infinite }
              """,
        };
        var html = new StringBuilder("<body>");
        for (var i = 0; i < Elements; i++)
        {
            html.Append("<div></div>");
        }

        _doc = HtmlParser.Parse(html.Append("</body>").ToString());
        _doc.RecordLayoutMutations = true;
        _style = new StyleEngine(new CustomPropertyRegistry());
        _style.AddStyleSheet(CssParser.ParseStyleSheet(css));
        _session = new LayoutSession(_style) { VerifyAgainstFullRebuild = false, ScrollState = new Starling.Layout.Scroll.ScrollStateStore() };
        _frameStyle = box => box is { Element: { } element, Style: { } style } ? _style.Compositor.Sample(element, style) : box.Style;
        _displayList = new RetainedDisplayList();
        _style.AnimationEngine.Tick(0);
        _session.Layout(_doc, Viewport, DefaultTextMeasurer.Instance, nowMs: 0);
        _clock = 0;
    }

    // The phases of Frame, so their differences give the style, layout and paint shares.
    [Benchmark]
    public int Tick()
    {
        _clock += FrameMs;
        return _style.AnimationEngine.Tick(_clock);
    }

    [Benchmark]
    public BlockBox TickAndLayout()
    {
        _clock += FrameMs;
        _style.AnimationEngine.Tick(_clock);
        return _session.Layout(_doc, Viewport, DefaultTextMeasurer.Instance, _clock);
    }

    [Benchmark]
    public int StaticDisplayList()
        => new DisplayListBuilder().Build(_session.Layout(_doc, Viewport, DefaultTextMeasurer.Instance, _clock)).Items.Count;

    [Benchmark]
    public int Frame()
    {
        _clock += FrameMs;
        _style.AnimationEngine.Tick(_clock);
        var root = _session.Layout(_doc, Viewport, DefaultTextMeasurer.Instance, _clock);
        var changing = _style.Compositor.ElementsChangingOnly(DisplayListBuilder.IsPatchable);
        return _displayList.Frame(_session.Version, changing, root, viewport: null, _frameStyle).Items.Count;
    }
}
