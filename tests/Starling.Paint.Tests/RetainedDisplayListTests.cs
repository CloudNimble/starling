// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.PropertiesValues;
using Starling.Html;
using Starling.Layout;
using Starling.Layout.Box;
using Starling.Layout.Incremental;
using Starling.Layout.Text;
using Starling.Paint.DisplayList;
using Starling.Spec;

namespace Starling.Paint.Tests;

/// <summary>
/// The display list a frame takes from the last frame equals the list built
/// for that frame from scratch.
/// </summary>
[TestClass]
[Spec("css-transforms-1", "https://www.w3.org/TR/css-transforms-1/#transform-rendering", "6")]
public sealed class RetainedDisplayListTests
{
    private static readonly Size Viewport = new(200, 120);

    // The times include both ends of a loop, where the rotation is the
    // identity, and the times an opacity reaches 0 and 1.
    private static readonly double[] Times = [0, 100, 250, 500, 750, 1000, 1100, 1500];

    [SpecFact]
    [DataRow("@keyframes a { to { transform: rotate(360deg) translateX(10px) } } div { animation: a 1s linear infinite }")]
    [DataRow("@keyframes a { 0% { opacity: 1 } 50% { opacity: 0 } 100% { opacity: 1 } } div { animation: a 1s linear infinite }")]
    [DataRow("@keyframes a { from { filter: blur(0px) } to { filter: blur(4px) } } div { animation: a 1s linear infinite alternate }")]
    [DataRow("@keyframes a { from { transform: scale(1); opacity: 0.5 } to { transform: scale(2) rotate(45deg); opacity: 1 } } div { animation: a 1s linear infinite }")]
    [DataRow("@keyframes a { from { transform: none } to { transform: translate(20px, 5px) } } div:first-child { animation: a 0.5s linear infinite }")]
    [DataRow("""
        @property --angle { syntax: "<angle>"; inherits: false; initial-value: 0deg; }
        @keyframes a { to { --angle: 360deg } }
        div { animation: a 1s linear infinite; transform: rotate(var(--angle)) }
        """)]
    [DataRow("@keyframes a { from { background-color: #ff0000 } to { background-color: #0000ff } } div { animation: a 1s linear infinite }")]
    public void A_frame_paints_the_list_a_build_from_scratch_paints(string css)
    {
        var doc = HtmlParser.Parse("<body><div><p>one</p></div><div><span>two</span></div><p>three</p></body>");
        doc.RecordLayoutMutations = true;
        var style = new StyleEngine(new CustomPropertyRegistry());
        style.AddStyleSheet(CssParser.ParseStyleSheet("div { width: 40px; height: 30px; margin: 4px; background: #208040 } " + css));
        var session = new LayoutSession(style, loggerFactory: NullLoggerFactory.Instance) { VerifyAgainstFullRebuild = false };
        ComputedStyle? FrameStyle(Box box)
            => box is { Element: { } element, Style: { } boxStyle } ? style.Compositor.Sample(element, boxStyle) : box.Style;
        var retained = new RetainedDisplayList();

        foreach (var time in Times)
        {
            style.AnimationEngine.Tick(time);
            var root = session.Layout(doc, Viewport, DefaultTextMeasurer.Instance, time);
            var changing = style.Compositor.ElementsChangingOnly(DisplayListBuilder.IsPatchable);
            var frame = Describe(retained.Frame(session.Version, changing, root, viewport: null, FrameStyle));

            var reference = Describe(new DisplayListBuilder().Build(root, FrameStyle));

            frame.Should().Equal(reference, $"the frame at {time} ms paints as a build from scratch");
        }
    }

    private static List<string> Describe(Starling.Paint.DisplayList.DisplayList list)
        => [.. list.Items.Select(item => item is PushFilter filter
            ? $"PushFilter {filter.Bounds} {string.Join(", ", filter.Filters)}"
            : item.ToString()!)];
}
