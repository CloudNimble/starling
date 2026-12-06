// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Transforms;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssAnimations1;

/// <summary>
/// <c>var()</c> in <c>@keyframes</c> declarations is substituted with the custom
/// properties of the element the animation runs on. Computed keyframes are live
/// (Web Animations 1 §5.3.2), and a declaration that is invalid at computed-value
/// time leaves its keyframe out for that property (CSS Animations 1 §3).
/// </summary>
[TestClass]
[Spec("css-animations-1", "https://www.w3.org/TR/css-animations-1/#keyframes", section: "3")]
public sealed class KeyframeVarSubstitutionTests
{
    private static (StyleEngine Engine, Element First, Element Second) Setup(string css)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var first = doc.CreateElement("div");
        var second = doc.CreateElement("div");
        second.SetAttribute("class", "second");
        html.AppendChild(first);
        html.AppendChild(second);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        engine.ComputeWithAnimations(first, 0);
        engine.ComputeWithAnimations(second, 0);
        return (engine, first, second);
    }

    private static CssValue At(StyleEngine engine, Element element, double ms, PropertyId property)
    {
        engine.AnimationEngine.Tick(ms);
        return engine.ComputeWithAnimations(element, ms).Get(property);
    }

    private static double Px(CssValue value) => value.Should().BeOfType<CssLength>().Subject.Value;

    [SpecFact]
    public void Top_level_var_uses_the_animated_elements_custom_properties()
    {
        var (engine, first, second) = Setup("""
            @keyframes grow { from { width: var(--from) } to { width: var(--to) } }
            div { --from: 100px; --to: 300px; animation: grow 1s linear }
            .second { --to: 500px }
            """);

        Px(At(engine, first, 250, PropertyId.Width)).Should().BeApproximately(150, 1e-6);
        Px(At(engine, second, 250, PropertyId.Width)).Should().BeApproximately(200, 1e-6);
    }

    [Spec("css-text-decor-3", "https://www.w3.org/TR/css-text-decor-3/#text-shadow-property", section: "4")]
    [SpecFact]
    public void Typed_keyframe_from_var_interpolates_like_the_literal()
    {
        var (engine, first, second) = Setup("""
            @keyframes glow { from { text-shadow: var(--from) } to { text-shadow: 20px 0 0 #f00 } }
            @keyframes literal { from { text-shadow: 0px 0 0 #f00 } to { text-shadow: 20px 0 0 #f00 } }
            div { --from: 0px 0 0 #f00; animation: glow 1s linear }
            .second { animation: literal 1s linear }
            """);

        var withVar = At(engine, first, 250, PropertyId.TextShadow).Should().BeOfType<CssTextShadow>().Subject;
        var literal = At(engine, second, 250, PropertyId.TextShadow).Should().BeOfType<CssTextShadow>().Subject;
        withVar.Layers.Should().Equal(literal.Layers);
        withVar.Layers.Single().OffsetX.Should().BeApproximately(5, 1e-6);
    }

    [SpecFact]
    public void Var_inside_math_function_is_substituted_before_interpolation()
    {
        var (engine, first, _) = Setup("""
            @keyframes slide { from { transform: translateX(calc(var(--x) * -1)) } to { transform: translateX(0px) } }
            div { --x: 200px; animation: slide 1s linear }
            """);

        var transform = At(engine, first, 250, PropertyId.Transform);
        TransformParser.AsList(transform)!.ToMatrix(TransformContext.Empty).M41.Should().BeApproximately(-150, 1e-6);
    }

    [SpecFact]
    public void Fallback_applies_only_when_the_custom_property_is_missing()
    {
        var (engine, first, _) = Setup("""
            @keyframes grow { from { width: var(--from, 999px) } to { width: var(--missing, 300px) } }
            div { --from: 100px; animation: grow 1s linear }
            """);

        Px(At(engine, first, 500, PropertyId.Width)).Should().BeApproximately(200, 1e-6);
    }

    [SpecFact]
    public void Shorthand_with_var_expands_to_substituted_longhands()
    {
        var (engine, first, _) = Setup("""
            @keyframes shift { from { margin: var(--m) 0px } to { margin: 40px 10px } }
            div { --m: 20px; animation: shift 1s linear }
            """);

        Px(At(engine, first, 500, PropertyId.MarginTop)).Should().BeApproximately(30, 1e-6);
        Px(At(engine, first, 500, PropertyId.MarginLeft)).Should().BeApproximately(5, 1e-6);
    }

    [SpecFact]
    public void Reference_without_value_or_fallback_drops_that_keyframe_for_the_property()
    {
        var (engine, first, _) = Setup("""
            @keyframes grow {
                from { width: 100px }
                50% { width: var(--missing); height: calc(var(--missing) * 2) }
                to { width: 300px }
            }
            div { animation: grow 1s linear }
            """);

        Px(At(engine, first, 250, PropertyId.Width)).Should().BeApproximately(150, 1e-6);
        engine.ComputeWithAnimations(first, 250).Get(PropertyId.Height)
            .Should().Be(engine.Compute(first).Get(PropertyId.Height));
    }

    [SpecFact]
    public void Custom_property_change_during_the_animation_is_picked_up()
    {
        var (engine, first, _) = Setup("""
            @keyframes grow { from { width: 100px } to { width: var(--to) } }
            div { --to: 300px; animation: grow 1s linear }
            """);

        Px(At(engine, first, 250, PropertyId.Width)).Should().BeApproximately(150, 1e-6);
        first.SetAttribute("style", "--to: 500px");
        Px(At(engine, first, 500, PropertyId.Width)).Should().BeApproximately(300, 1e-6);
    }

    [SpecFact]
    public void Env_and_color_function_references_are_substituted()
    {
        var (engine, first, _) = Setup("""
            @keyframes k {
                from { width: env(not-a-variable, 100px); color: rgb(var(--r) 0 0) }
                to { width: 300px; color: rgb(var(--r) 0 0) }
            }
            div { --r: 255; animation: k 1s linear }
            """);

        Px(At(engine, first, 500, PropertyId.Width)).Should().BeApproximately(200, 1e-6);
        ComputedStyle.ToCssText(At(engine, first, 500, PropertyId.Color)).Should().Be("rgb(255, 0, 0)");
    }
}
