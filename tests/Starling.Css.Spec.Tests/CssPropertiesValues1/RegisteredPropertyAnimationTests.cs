// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Animations;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.PropertiesValues;
using Starling.Css.Transforms;
using Starling.Css.Values;
using Starling.Dom;

namespace Starling.Css.Spec.Tests.CssPropertiesValues1;

/// <summary>
/// Registered custom properties animate and transition by their syntax, and
/// unregistered ones animate discretely in keyframes. An animated custom
/// property is substituted into the declarations that reference it on every
/// frame.
/// </summary>
[TestClass]
[Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#animation-behavior-of-custom-properties", section: "2.6")]
public sealed class RegisteredPropertyAnimationTests
{
    private sealed record Page(StyleEngine Engine, Element Parent, Element Child);

    private static Page Setup(string css)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var parent = doc.CreateElement("div");
        var child = doc.CreateElement("p");
        html.AppendChild(parent);
        parent.AppendChild(child);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        Frame(engine, html, 0);
        Frame(engine, parent, 0);
        Frame(engine, child, 0);
        return new Page(engine, parent, child);
    }

    private static ComputedStyle Frame(StyleEngine engine, Element element, double ms)
    {
        engine.AnimationEngine.Tick(ms);
        engine.TransitionEngine.Tick(ms);
        for (var e = element.ParentElement; e is not null; e = e.ParentElement)
        {
            engine.ComputeWithAnimations(e, ms);
        }

        return engine.ComputeWithAnimations(element, ms);
    }

    // Each element composes under its parent's frame, as a layout pass does.
    private static ComputedStyle FrameUnderParents(StyleEngine engine, Element element, double ms)
    {
        engine.AnimationEngine.Tick(ms);
        engine.TransitionEngine.Tick(ms);
        var chain = new Stack<Element>();
        for (var e = element; e is not null; e = e.ParentElement)
        {
            chain.Push(e);
        }

        ComputedStyle? frame = null;
        while (chain.TryPop(out var e))
        {
            frame = engine.ComputeWithAnimations(e, ms, parentFrame: frame);
        }

        return frame!;
    }

    private static string Register(string syntax, string initial, bool inherits = false)
        => $"@property --x {{ syntax: \"{syntax}\"; inherits: {(inherits ? "true" : "false")}; initial-value: {initial}; }}";

    [SpecFact]
    [DataRow("<length>", "0px", "0px", "100px", "0px", "25px", "50px", "100px")]
    [DataRow("<length>", "0px", "1em", "3em", "10px", "15px", "20px", "30px")]
    [DataRow("<number>", "0", "0", "10", "0", "2.5", "5", "10")]
    [DataRow("<integer>", "0", "0", "10", "0", "3", "5", "10")]
    [DataRow("<percentage>", "0%", "0%", "100%", "0%", "25%", "50%", "100%")]
    [DataRow("<length-percentage>", "0px", "10px", "50%", "10px", "calc(12.5% + 7.5px)", "calc(25% + 5px)", "50%")]
    [DataRow("<color>", "black", "red", "blue", "rgb(255, 0, 0)", "rgb(191, 0, 64)", "rgb(128, 0, 128)", "rgb(0, 0, 255)")]
    [DataRow("<color>", "black", "rgb(255 0 0 / 0)", "blue", "rgba(255, 0, 0, 0)", "rgba(0, 0, 255, 0.25)", "rgba(0, 0, 255, 0.5)", "rgb(0, 0, 255)")]
    [DataRow("<angle>", "0deg", "0deg", "1turn", "0deg", "90deg", "180deg", "360deg")]
    [DataRow("<time>", "0s", "0s", "1000ms", "0s", "0.25s", "0.5s", "1s")]
    [DataRow("<resolution>", "1dppx", "1dppx", "3dppx", "1dppx", "1.5dppx", "2dppx", "3dppx")]
    [DataRow("<transform-function>", "scale(1)", "translateX(0px)", "translateX(100px)", "translateX(0px)", "translateX(25px)", "translateX(50px)", "translateX(100px)")]
    [DataRow("<transform-list>", "scale(1)", "rotate(0deg) translateX(0px)", "rotate(80deg) translateX(40px)", "rotate(0deg) translateX(0px)", "rotate(20deg) translateX(10px)", "rotate(40deg) translateX(20px)", "rotate(80deg) translateX(40px)")]
    [DataRow("<length>+", "0px", "0px 10px", "100px 20px", "0px 10px", "25px 12.5px", "50px 15px", "100px 20px")]
    [DataRow("<length>#", "0px", "0px, 10px", "100px, 20px", "0px, 10px", "25px, 12.5px", "50px, 15px", "100px, 20px")]
    [DataRow("<length>+", "0px", "0px", "10px 20px", "0px", "0px", "10px 20px", "10px 20px")]
    [DataRow("<length> | auto", "auto", "0px", "auto", "0px", "0px", "auto", "auto")]
    [DataRow("<length> | auto", "auto", "0px", "100px", "0px", "25px", "50px", "100px")]
    [DataRow("<custom-ident>", "none", "a", "b", "a", "a", "b", "b")]
    [DataRow("<string>", "\"\"", "\"a\"", "\"b\"", "\"a\"", "\"a\"", "\"b\"", "\"b\"")]
    [DataRow("*", "x", "1px", "3px", "1px", "1px", "3px", "3px")]
    [DataRow("<url>", "url(\"data:,\")", "url(\"data:,a\")", "url(\"data:,b\")", "url(\"data:,a\")", "url(\"data:,a\")", "url(\"data:,b\")", "url(\"data:,b\")")]
    [DataRow("<image>", "url(\"data:,\")", "url(\"data:,a\")", "linear-gradient(red, blue)", "url(\"data:,a\")", "url(\"data:,a\")", "linear-gradient(red, blue)", "linear-gradient(red, blue)")]
    public void A_registered_property_interpolates_by_its_syntax(
        string syntax, string initial, string from, string to, string at0, string at25, string at50, string at100)
    {
        var page = Setup(Register(syntax, initial) + $$"""
            @keyframes k { from { --x: {{from}} } to { --x: {{to}} } }
            div { font-size: 10px; animation: k 1s linear forwards }
            """);

        string At(double ms) => Frame(page.Engine, page.Parent, ms).GetPropertyValue("--x");

        At(0).Should().Be(at0);
        At(250).Should().Be(at25);
        At(500).Should().Be(at50);
        At(1000).Should().Be(at100);
    }

    [SpecFact]
    public void An_unregistered_property_animates_discretely_and_substitutes_each_frame()
    {
        var page = Setup("""
            @keyframes k { from { --w: 10px } to { --w: 30px } }
            div { width: var(--w); animation: k 1s linear }
            """);

        var early = Frame(page.Engine, page.Parent, 250);
        early.GetPropertyValue("--w").Should().Be("10px");
        early.Get(PropertyId.Width).Should().Be(new CssLength(10, CssLengthUnit.Px));

        var late = Frame(page.Engine, page.Parent, 750);
        late.GetPropertyValue("--w").Should().Be("30px");
        late.Get(PropertyId.Width).Should().Be(new CssLength(30, CssLengthUnit.Px));
    }

    [Spec("css-transforms-1", "https://www.w3.org/TR/css-transforms-1/#transform-property", section: "6")]
    [SpecFact]
    public void An_animated_angle_drives_a_transform_that_references_it()
    {
        var page = Setup(Register("<angle>", "0deg") + """
            @keyframes spin { to { --x: 360deg } }
            div { transform: rotate(var(--x)); animation: spin 1s linear }
            """);

        double Degrees(double ms)
        {
            var matrix = TransformParser.AsList(Frame(page.Engine, page.Parent, ms).Get(PropertyId.Transform))!.ToMatrix(TransformContext.Empty);
            return Math.Atan2(matrix.M12, matrix.M11) * 180 / Math.PI;
        }

        Degrees(250).Should().BeApproximately(90, 1e-6);
        Degrees(500).Should().BeApproximately(180, 1e-6);
    }

    [SpecFact]
    [Spec("css-values-4", "https://www.w3.org/TR/css-values-4/#font-relative-lengths", section: "6.1.1")]
    public void A_font_relative_registered_length_follows_an_animated_font()
    {
        var page = Setup(Register("<length>", "0px", inherits: true) + """
            @keyframes f { from { font-size: 10px } to { font-size: 30px } }
            div { --x: 2em; animation: f 1s linear }
            p { width: var(--x) }
            """);

        FrameUnderParents(page.Engine, page.Parent, 500).GetPropertyValue("--x").Should().Be("40px");
        var child = FrameUnderParents(page.Engine, page.Child, 500);
        child.GetPropertyValue("--x").Should().Be("40px");
        child.Get(PropertyId.Width).Should().Be(new CssLength(40, CssLengthUnit.Px));
    }

    [SpecFact]
    [Spec("css-values-4", "https://www.w3.org/TR/css-values-4/#font-relative-lengths", section: "6.1.1")]
    public void A_font_relative_registered_length_follows_an_inherited_animated_font()
    {
        var page = Setup(Register("<length>", "0px") + """
            @keyframes f { from { font-size: 10px } to { font-size: 30px } }
            div { animation: f 1s linear }
            p { --x: 2em; width: var(--x) }
            """);

        var child = FrameUnderParents(page.Engine, page.Child, 500);
        child.GetPropertyValue("--x").Should().Be("40px");
        child.Get(PropertyId.Width).Should().Be(new CssLength(40, CssLengthUnit.Px));
    }

    [SpecFact]
    public void An_inherited_animated_property_reaches_descendants_that_use_it()
    {
        var page = Setup(Register("<color>", "black", inherits: true) + """
            @keyframes k { from { --x: red } to { --x: blue } }
            div { animation: k 1s linear }
            p { color: var(--x) }
            """);

        var child = Frame(page.Engine, page.Child, 500);
        child.GetPropertyValue("--x").Should().Be("rgb(128, 0, 128)");
        child.Get(PropertyId.Color).ToString().Should().Be("rgb(128, 0, 128)");
    }

    [SpecFact]
    public void A_non_inherited_animated_property_stays_on_its_element()
    {
        var page = Setup(Register("<length>", "7px") + """
            @keyframes k { from { --x: 0px } to { --x: 100px } }
            div { animation: k 1s linear }
            p { width: var(--x) }
            """);

        Frame(page.Engine, page.Parent, 500).GetPropertyValue("--x").Should().Be("50px");
        var child = Frame(page.Engine, page.Child, 500);
        child.GetPropertyValue("--x").Should().Be("7px");
        child.Get(PropertyId.Width).Should().Be(new CssLength(7, CssLengthUnit.Px));
    }

    [SpecFact]
    public void A_custom_property_that_references_an_animated_one_follows_it()
    {
        var page = Setup(Register("<length>", "0px", inherits: true) + """
            @keyframes k { from { --x: 0px } to { --x: 100px } }
            div { animation: k 1s linear }
            p { --y: calc(var(--x) * 2); width: var(--y) }
            """);

        var child = Frame(page.Engine, page.Child, 250);
        child.Get(PropertyId.Width).Should().Be(new CssLength(50, CssLengthUnit.Px));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#cycles", section: "3.3")]
    [SpecFact]
    public void A_keyframe_value_on_a_var_cycle_is_invalid_at_computed_value_time()
    {
        var page = Setup(Register("<length>", "5px") + """
            @keyframes k { from, to { --x: var(--y) } }
            div { --y: calc(var(--x) + 10px); animation: k 1s linear; width: var(--x) }
            """);

        var style = Frame(page.Engine, page.Parent, 500);
        style.GetPropertyValue("--x").Should().Be("5px");
        style.Get(PropertyId.Width).Should().Be(new CssLength(5, CssLengthUnit.Px));
    }

    [Spec("css-transitions-1", "https://www.w3.org/TR/css-transitions-1/#starting", section: "3")]
    [SpecFact]
    public void A_registered_length_transitions_and_reports_its_name()
    {
        var page = Setup(Register("<length>", "0px") + """
            div { --x: 0px; width: var(--x); transition: --x 1s linear }
            div.on { --x: 100px }
            """);

        page.Parent.SetAttribute("class", "on");
        Frame(page.Engine, page.Parent, 0);
        var mid = Frame(page.Engine, page.Parent, 250);

        mid.GetPropertyValue("--x").Should().Be("25px");
        mid.Get(PropertyId.Width).Should().Be(new CssLength(25, CssLengthUnit.Px));
        Frame(page.Engine, page.Parent, 1000).GetPropertyValue("--x").Should().Be("100px");

        var events = new List<AnimationEventRecord>();
        page.Engine.TransitionEngine.DrainPendingEvents(events);
        events.Select(e => (e.Kind, e.Name)).Should().Equal(
            (AnimationEventKind.TransitionRun, "--x"),
            (AnimationEventKind.TransitionStart, "--x"),
            (AnimationEventKind.TransitionEnd, "--x"));
    }

    [Spec("css-transitions-1", "https://www.w3.org/TR/css-transitions-1/#transition-property-property", section: "2.1")]
    [SpecFact]
    public void Transition_all_covers_registered_but_not_unregistered_properties()
    {
        var page = Setup(Register("<number>", "0") + """
            div { --x: 0; --u: 0; transition: all 1s linear }
            div.on { --x: 8; --u: 8 }
            """);

        page.Parent.SetAttribute("class", "on");
        Frame(page.Engine, page.Parent, 0);
        var mid = Frame(page.Engine, page.Parent, 250);

        mid.GetPropertyValue("--x").Should().Be("2");
        mid.GetPropertyValue("--u").Should().Be("8");
    }
}
