using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Spec;

namespace Starling.Css.Tests;

[Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/")]

[TestClass]
public sealed class AnimationCompositorTests
{
    private static StyleEngine MakeEngine(string css)
    {
        var engine = new StyleEngine(includeUserAgentStyleSheet: false);
        var sheet = new CssParser(css).ParseStyleSheet(StyleOrigin.Author);
        engine.AddStyleSheet(sheet);
        return engine;
    }

    private static Element MakeDiv()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var body = doc.CreateElement("body");
        html.AppendChild(body);
        var div = doc.CreateElement("div");
        body.AppendChild(div);
        return div;
    }

    [TestMethod]
    public void Transition_interpolates_opacity_change_over_time()
    {
        var engine = MakeEngine("""
            div { transition: opacity 1s linear; opacity: 1; }
            div.faded { opacity: 0; }
        """);
        var el = MakeDiv();

        // Prime the snapshot at opacity:1.
        var s1 = engine.ComputeWithAnimations(el, nowMs: 0);
        ((CssNumber)s1.Get(PropertyId.Opacity)).Value.Should().Be(1);

        // Toggle class so the cascaded value flips to 0; this should
        // start a transition starting from 1.
        el.SetAttribute("class", "faded");
        var s2 = engine.ComputeWithAnimations(el, nowMs: 0);
        // At t=0 the transition has only just started — value is still 1.
        ((CssNumber)s2.Get(PropertyId.Opacity)).Value.Should().BeApproximately(1, 1e-6);

        // Advance to the midpoint.
        engine.TransitionEngine.Tick(500);
        var s3 = engine.ComputeWithAnimations(el, nowMs: 500);
        ((CssNumber)s3.Get(PropertyId.Opacity)).Value.Should().BeApproximately(0.5, 1e-6);

        // At the end the transition has dropped out and the static cascade
        // value (0) wins.
        engine.TransitionEngine.Tick(1000);
        var s4 = engine.ComputeWithAnimations(el, nowMs: 1000);
        ((CssNumber)s4.Get(PropertyId.Opacity)).Value.Should().BeApproximately(0, 1e-6);
    }

    [TestMethod]
    [DataRow("transform", "translateX(10px)")]
    [DataRow("transform", "translateX(0) scale(1)")]
    [DataRow("box-shadow", "0 0 4px rgb(0, 0, 0)")]
    [DataRow("background-image", "linear-gradient(red, blue)")]
    public void Recomputing_an_unchanged_value_starts_no_transition(string property, string value)
    {
        var engine = MakeEngine($"div {{ transition: {property} 1s linear; {property}: {value}; }}");
        var el = MakeDiv();

        foreach (var nowMs in new double[] { 0, 100, 200 })
        {
            engine.TransitionEngine.Tick(nowMs);
            engine.ComputeWithAnimations(el, nowMs);
        }

        engine.TransitionEngine.ActiveCount.Should().Be(0);
    }

    [TestMethod]
    public void Transform_transition_progresses_and_ends_while_the_cascade_reruns()
    {
        var engine = MakeEngine("""
            div { transition: transform 1s linear; transform: translateX(0px); }
            div.moved { transform: translateX(100px); }
        """);
        var el = MakeDiv();
        engine.ComputeWithAnimations(el, nowMs: 0);
        el.SetAttribute("class", "moved");
        engine.ComputeWithAnimations(el, nowMs: 0);

        engine.TransitionEngine.Tick(250);
        engine.ComputeWithAnimations(el, nowMs: 250);
        engine.TransitionEngine.Tick(500);
        var halfway = engine.ComputeWithAnimations(el, nowMs: 500);

        var translate = ((CssTransform)halfway.Get(PropertyId.Transform)).Functions.Should().ContainSingle()
            .Which.Should().BeOfType<CssTranslate>().Subject;
        translate.X.Value.Should().BeApproximately(50, 1e-6);

        engine.TransitionEngine.Tick(1000);
        engine.ComputeWithAnimations(el, nowMs: 1000);
        engine.TransitionEngine.Tick(1100);
        engine.ComputeWithAnimations(el, nowMs: 1100);
        engine.TransitionEngine.ActiveCount.Should().Be(0);
    }

    private const string TransitionsSpec = "https://www.w3.org/TR/css-transitions-1/";

    private static double Opacity(ComputedStyle style) => ((CssNumber)style.Get(PropertyId.Opacity)).Value;

    private static double TranslateX(ComputedStyle style)
    {
        var value = style.Get(PropertyId.Transform);
        var transform = value as CssTransform ?? CssTransformParser.Parse(value);
        return transform.Functions.Should().ContainSingle().Which.Should().BeOfType<CssTranslate>().Subject.X.Value;
    }

    private static ComputedStyle At(StyleEngine engine, Element el, double nowMs)
    {
        engine.TransitionEngine.Tick(nowMs);
        return engine.ComputeWithAnimations(el, nowMs);
    }

    private static (StyleEngine Engine, Element Element) FadeAndSlide(string transition)
    {
        var engine = MakeEngine($$"""
            div { {{transition}}; opacity: 1; transform: translateX(0px); }
            div.on { opacity: 0; transform: translateX(100px); }
        """);
        var el = MakeDiv();
        engine.ComputeWithAnimations(el, nowMs: 0);
        el.SetAttribute("class", "on");
        engine.ComputeWithAnimations(el, nowMs: 0);
        return (engine, el);
    }

    [SpecFact]
    [Spec("css-transitions-1", TransitionsSpec, "2.1")]
    public void Transition_all_animates_every_changed_property()
    {
        var (engine, el) = FadeAndSlide("transition: all 400ms linear");

        var halfway = At(engine, el, 200);
        Opacity(halfway).Should().BeApproximately(0.5, 1e-6);
        TranslateX(halfway).Should().BeApproximately(50, 1e-6);

        var done = At(engine, el, 400);
        Opacity(done).Should().Be(0);
        TranslateX(done).Should().Be(100);
        engine.TransitionEngine.ActiveCount.Should().Be(0);
    }

    [SpecFact]
    [Spec("css-transitions-1", TransitionsSpec, "2.1")]
    [DataRow("transition: all 400ms linear, opacity 100ms linear", 0.5, 12.5)]
    [DataRow("transition: opacity 100ms linear, all 400ms linear", 0.875, 12.5)]
    [DataRow("transition-property: all, opacity; transition-duration: 400ms, 100ms; transition-timing-function: linear", 0.5, 12.5)]
    [DataRow("transition-property: opacity, transform, opacity; transition-duration: 100ms, 400ms; transition-timing-function: linear", 0.5, 12.5)]
    public void Last_matching_transition_property_entry_sets_the_timing(string transition, double opacityAt50, double translateAt50)
    {
        var (engine, el) = FadeAndSlide(transition);

        var early = At(engine, el, 50);

        Opacity(early).Should().BeApproximately(opacityAt50, 1e-6);
        TranslateX(early).Should().BeApproximately(translateAt50, 1e-6);
    }

    [SpecFact]
    [Spec("css-transitions-1", TransitionsSpec, "2.5")]
    public void Bare_duration_shorthand_transitions_all_properties()
    {
        var (engine, el) = FadeAndSlide("transition-property: opacity; transition: 400ms");

        var halfway = At(engine, el, 200);
        Opacity(halfway).Should().BeInRange(0.01, 0.99);
        TranslateX(halfway).Should().BeInRange(1, 99);

        var done = At(engine, el, 400);
        Opacity(done).Should().Be(0);
        TranslateX(done).Should().Be(100);
    }

    [SpecFact]
    [Spec("css-transitions-1", TransitionsSpec, "2.1")]
    [DataRow("transition: none")]
    [DataRow("transition: all 400ms linear; transition-property: none")]
    [DataRow("transition: all 400ms linear, opacity 0s, transform 0s")]
    public void Changes_without_a_running_transition_apply_at_once(string transition)
    {
        var (engine, el) = FadeAndSlide(transition);

        var changed = engine.ComputeWithAnimations(el, nowMs: 0);

        Opacity(changed).Should().Be(0);
        TranslateX(changed).Should().Be(100);
        engine.TransitionEngine.ActiveCount.Should().Be(0);
    }

    [SpecFact]
    [Spec("css-transitions-1", TransitionsSpec, "3")]
    public void Values_that_cannot_be_interpolated_change_at_once_under_all()
    {
        var engine = MakeEngine("""
            div { transition: all 400ms linear; visibility: visible; width: auto; background-image: none; opacity: 1; }
            div.on { visibility: hidden; width: 100px; background-image: linear-gradient(red, blue); opacity: 0; }
        """);
        var el = MakeDiv();
        engine.ComputeWithAnimations(el, nowMs: 0);
        el.SetAttribute("class", "on");
        var expected = engine.Compute(el);

        var changed = engine.ComputeWithAnimations(el, nowMs: 0);

        foreach (var property in new[] { PropertyId.Visibility, PropertyId.Width, PropertyId.BackgroundImage })
        {
            ComputedStyle.ToCssText(changed.Get(property)).Should().Be(ComputedStyle.ToCssText(expected.Get(property)),
                $"{property} has no interpolation here");
        }
        Opacity(changed).Should().Be(1);
        Opacity(At(engine, el, 400)).Should().Be(0);
        engine.TransitionEngine.ActiveCount.Should().Be(0);
    }

    [SpecFact]
    [Spec("css-transitions-1", TransitionsSpec, "3")]
    public void Transition_declared_by_the_changed_style_starts_from_the_old_value()
    {
        var engine = MakeEngine("""
            div { opacity: 1; }
            div.on { transition: opacity 400ms linear; opacity: 0; }
        """);
        var el = MakeDiv();
        engine.ComputeWithAnimations(el, nowMs: 0);
        el.SetAttribute("class", "on");
        engine.ComputeWithAnimations(el, nowMs: 0);

        Opacity(At(engine, el, 200)).Should().BeApproximately(0.5, 1e-6);
    }

    [SpecFact]
    [Spec("css-transitions-1", TransitionsSpec, "3")]
    public void Unchanged_style_under_all_starts_no_transition()
    {
        var engine = MakeEngine("""
            div { transition: all 400ms; color: rgb(10, 20, 30); background-color: #abc; opacity: 0.5;
                  width: 50%; height: 3em; margin: 1px 2% auto 4px; padding: 1em; border: 2px solid red;
                  font-size: 1.5em; line-height: 1.2; letter-spacing: 1px; word-spacing: 2px;
                  transform: translateX(10px) rotate(5deg) scale(1.1);
                  box-shadow: 0 0 4px rgb(0, 0, 0), inset 1px 1px red; text-shadow: 1px 1px 2px blue;
                  background-image: linear-gradient(red, blue); top: 1px; left: 2px; }
        """);
        var el = MakeDiv();

        foreach (var nowMs in new double[] { 0, 100, 200 })
        {
            At(engine, el, nowMs);
        }

        engine.TransitionEngine.ActiveCount.Should().Be(0);
    }

    [TestMethod]
    public void Animation_overrides_static_cascade_opacity()
    {
        var engine = MakeEngine("""
            @keyframes fade { 0% { opacity: 0 } 100% { opacity: 1 } }
            div { animation: fade 1s linear; opacity: 0.5 }
        """);
        var el = MakeDiv();

        // First compute primes the animation engine.
        engine.ComputeWithAnimations(el, nowMs: 0);

        // Sample at 500ms — keyframe interpolation gives 0.5 which happens
        // to match the static cascade, so advance to 250 instead to prove
        // the animation is what's driving the value (not the cascade).
        engine.AnimationEngine.Tick(250);
        var sampled = engine.ComputeWithAnimations(el, nowMs: 250);
        ((CssNumber)sampled.Get(PropertyId.Opacity)).Value
            .Should().BeApproximately(0.25, 1e-6);
    }

    [TestMethod]
    public void Transition_wins_over_animation_on_same_property()
    {
        // CSS Animations 1 §3.2: transitions are layered above animations.
        var engine = MakeEngine("""
            @keyframes fade { 0% { opacity: 0 } 100% { opacity: 1 } }
            div { transition: opacity 1s linear; animation: fade 1s linear; opacity: 1 }
            div.x { opacity: 0 }
        """);
        var el = MakeDiv();

        // Prime + start animation.
        engine.ComputeWithAnimations(el, nowMs: 0);

        // Toggle a class so opacity:1 -> opacity:0 — starts a transition.
        el.SetAttribute("class", "x");
        engine.ComputeWithAnimations(el, nowMs: 0);

        // At t=500: animation alone would be 0.5; transition from 1->0
        // is also 0.5. Make the animation be at a different value (0.75)
        // by jumping animation clock past transition clock, then verify
        // the transition value (0.5 — transition advanced to 500/1000)
        // wins.
        engine.AnimationEngine.Tick(750);
        engine.TransitionEngine.Tick(500);
        var sampled = engine.ComputeWithAnimations(el, nowMs: 500);
        // Transition: from 1, to 0, over 1000ms — at 500ms → 0.5.
        // Animation: 750/1000 progress → opacity 0.75. Transition wins.
        ((CssNumber)sampled.Get(PropertyId.Opacity)).Value
            .Should().BeApproximately(0.5, 1e-6);
    }

    [TestMethod]
    public void Forget_clears_per_element_state()
    {
        var engine = MakeEngine("""
            @keyframes fade { 0% { opacity: 0 } 100% { opacity: 1 } }
            div { animation: fade 1s linear; opacity: 0 }
        """);
        var el = MakeDiv();
        engine.ComputeWithAnimations(el, nowMs: 0);
        engine.AnimationEngine.ActiveCount.Should().BeGreaterThan(0);

        engine.Compositor.Forget(el);
        engine.AnimationEngine.Forget(el);
        engine.TransitionEngine.Forget(el);

        engine.AnimationEngine.ActiveCount.Should().Be(0);
    }

    [TestMethod]
    public void No_animation_no_transition_passes_through_static_values()
    {
        var engine = MakeEngine("div { color: red }");
        var el = MakeDiv();

        var statics = engine.Compute(el);
        var composed = engine.ComputeWithAnimations(el, nowMs: 0);
        composed.Get(PropertyId.Color).Should().BeEquivalentTo(statics.Get(PropertyId.Color));
    }
}
