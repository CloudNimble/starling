// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Animations;
using Starling.Css.Cascade;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.PropertiesValues;
using Starling.Dom;

namespace Starling.Css.Spec.Tests.CssMasking1;

/// <summary>
/// The computed and serialised values of <c>clip-path</c> basic shapes and
/// their interpolation (CSS Shapes 1 §4, CSS Masking 1 §6.1).
/// </summary>
[TestClass]
[Spec("css-shapes-1", "https://drafts.csswg.org/css-shapes-1/#basic-shape-functions", section: "4")]
public sealed class ClipPathValueTests
{
    private static ComputedStyle Compute(string declarations)
    {
        var document = new Document();
        var element = document.CreateElement("div");
        document.AppendChild(element);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("div { font-size: 10px; " + declarations + " }"));
        return engine.Compute(element)!;
    }

    private static string Resolved(string clipPath)
    {
        var style = Compute("clip-path: " + clipPath);
        return new ComputedStyleDeclaration(name => style.GetResolvedPropertyValue(name, null, null)).GetPropertyValue("clip-path");
    }

    [Spec("css-shapes-1", "https://drafts.csswg.org/css-shapes-1/#basic-shape-computed-values", section: "4.7")]
    [DataRow("none", "none")]
    [DataRow("url(#c)", "url(\"#c\")")]
    [DataRow("padding-box", "padding-box")]
    [DataRow("circle()", "circle(at 50% 50%)")]
    [DataRow("circle(2em at left top)", "circle(20px at 0% 0%)")]
    [DataRow("circle(farthest-side at 10px 30%)", "circle(farthest-side at 10px 30%)")]
    [DataRow("ellipse()", "ellipse(at 50% 50%)")]
    [DataRow("ellipse(10px 20% at right)", "ellipse(10px 20% at 100% 50%)")]
    [DataRow("inset(10px)", "inset(10px)")]
    [DataRow("inset(1em 2em 1em 2em round 0)", "inset(10px 20px)")]
    [DataRow("inset(1px 2px 3px round 5px / 6px)", "inset(1px 2px 3px round 5px / 6px)")]
    [DataRow("inset(0 round 1px 2px 3px 4px) content-box", "inset(0px round 1px 2px 3px 4px) content-box")]
    [DataRow("polygon(evenodd, 0 0, 100% 0, 1em 100%)", "polygon(evenodd, 0px 0px, 100% 0px, 10px 100%)")]
    [DataRow("rect(10px 90% auto auto round 4px)", "inset(10px 10% 0% 0% round 4px)")]
    [DataRow("rect(10% 30px 40px 20%)", "inset(10% calc(100% - 30px) calc(100% - 40px) 20%)")]
    [DataRow("xywh(10% 20% 30% 40%)", "inset(20% 60% 40% 10%)")]
    [DataRow("xywh(10px 0 50% 2em)", "inset(0px calc(50% - 10px) calc(100% - 20px) 10px)")]
    [DataRow("path('M0,0 L 100 0 50 50z')", "path(\"M 0 0 L 100 0 L 50 50 z\")")]
    [DataRow("path(evenodd, \"m 0 0 h 10 a 5 5 0 1 0 10 10 v -1e1\") margin-box", "path(evenodd, \"m 0 0 h 10 a 5 5 0 1 0 10 10 v -10\") margin-box")]
    [SpecFact]
    public void Clip_paths_compute_and_serialise_in_their_canonical_form(string specified, string expected)
        => Resolved(specified).Should().Be(expected);

    [Spec("css-shapes-1", "https://drafts.csswg.org/css-shapes-1/#basic-shape-functions", section: "4")]
    [DataRow("path('L 0 0')")]
    [DataRow("path('M 0')")]
    [DataRow("path('M 0 0 X 1 1')")]
    [DataRow("rect(1px 2px 3px)")]
    [DataRow("xywh(0 0 -1px 10px)")]
    [DataRow("xywh(0 0 1px 1px round)")]
    [SpecFact]
    public void Invalid_shapes_leave_clip_path_at_none(string specified)
        => Resolved(specified).Should().Be("none");

    [Spec("css-shapes-1", "https://drafts.csswg.org/css-shapes-1/#basic-shape-interpolation", section: "4.6")]
    [DataRow("circle(10px at 0% 0%)", "circle(30px at 100% 50%)", "circle(20px at 50% 25%)")]
    [DataRow("ellipse(10px 20% at 0px 0px)", "ellipse(30px 40% at 10px 10px)", "ellipse(20px 30% at 5px 5px)")]
    [DataRow("inset(0px)", "inset(20px round 10px)", "inset(10px round 5px)")]
    [DataRow("inset(10px)", "inset(30%)", "inset(calc(15% + 5px))")]
    [DataRow("polygon(0px 0px, 10px 10px, 0px 20px)", "polygon(10px 0px, 30px 10px, 0px 40px)", "polygon(5px 0px, 20px 10px, 0px 30px)")]
    [DataRow("path('M 0 0 L 10 10')", "path('M 10 20 L 30 30')", "path(\"M 5 10 L 20 20\")")]
    [DataRow("rect(0 100% 100% 0)", "xywh(10px 10px 50% 50%)", "inset(5px calc(25% - 5px) calc(25% - 5px) 5px)")]
    [SpecFact]
    public void Matching_shapes_interpolate_component_wise(string from, string to, string expected)
        => Midpoint(from, to).Should().Be(expected);

    [Spec("css-shapes-1", "https://drafts.csswg.org/css-shapes-1/#basic-shape-interpolation", section: "4.6")]
    [DataRow("circle(10px)", "ellipse(10px 10px)")]
    [DataRow("circle(10px)", "circle(closest-side)")]
    [DataRow("polygon(0 0, 1px 1px, 0 2px)", "polygon(0 0, 1px 1px, 0 2px, 3px 3px)")]
    [DataRow("polygon(0 0, 1px 1px, 0 2px)", "polygon(evenodd, 0 0, 1px 1px, 0 2px)")]
    [DataRow("path('M 0 0 L 1 1')", "path('M 0 0 H 1')")]
    [DataRow("inset(1px) padding-box", "inset(2px) content-box")]
    [SpecFact]
    public void Mismatched_shapes_switch_at_the_midpoint(string from, string to)
    {
        var a = Compute("clip-path: " + from).Get(PropertyId.ClipPath);
        var b = Compute("clip-path: " + to).Get(PropertyId.ClipPath);
        Interpolator.Interpolate(PropertyId.ClipPath, a, b, 0.4).Should().BeSameAs(a);
        Interpolator.Interpolate(PropertyId.ClipPath, a, b, 0.6).Should().BeSameAs(b);
    }

    [Spec("css-masking-1", "https://drafts.csswg.org/css-masking-1/#the-clip-path", section: "6.1")]
    [SpecFact]
    public void Clip_path_is_animatable()
        => Interpolator.IsAnimatable(PropertyId.ClipPath).Should().BeTrue();

    private static string Midpoint(string from, string to)
    {
        var a = Compute("clip-path: " + from).Get(PropertyId.ClipPath);
        var b = Compute("clip-path: " + to).Get(PropertyId.ClipPath);
        return ComputedStyle.ToCssText(Interpolator.Interpolate(PropertyId.ClipPath, a, b, 0.5));
    }
}
