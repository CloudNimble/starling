using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Selectors;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssVariables1;

/// <summary>
/// <see href="https://www.w3.org/TR/css-variables-1/#using-variables">CSS Variables L1 §3</see>:
/// <c>var()</c> substitution.
/// </summary>
[TestClass]
[Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/", section: "3")]
public sealed class VarSubstitutionTests
{
    private static ComputedStyle Compute(string css)
    {
        var doc = new Document();
        var el = doc.CreateElement("div");
        doc.AppendChild(el);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return engine.Compute(el);
    }

    private static ComputedStyle ComputeChild(string css)
    {
        var doc = new Document();
        var parent = doc.CreateElement("section");
        var child = doc.CreateElement("div");
        doc.AppendChild(parent);
        parent.AppendChild(child);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return engine.Compute(child);
    }

    private static CssLength Px(double value) => new(value, CssLengthUnit.Px);

    [SpecFact]
    public void Var_with_fallback_uses_fallback_when_property_undefined()
    {
        // .x { color: var(--missing, red); }   →   computed color = red
        var style = Compute("div { color: var(--missing, red); }");
        style.GetColor(PropertyId.Color).Should().Be(new Starling.Css.Values.CssColor(255, 0, 0));
    }

    [SpecFact]
    public void Var_fallback_may_itself_contain_var()
    {
        // .x { color: var(--missing, var(--also-missing, blue)); } → blue
        var style = Compute("div { color: var(--missing, var(--also-missing, blue)); }");
        style.GetColor(PropertyId.Color).Should().Be(new Starling.Css.Values.CssColor(0, 0, 255));
    }

    [SpecFact]
    public void Var_alone_inside_calc_is_substituted()
    {
        var style = Compute("div { --s: 64px; width: calc(var(--s)); }");
        style.Get(PropertyId.Width).Should().Be(Px(64));
    }

    [SpecFact]
    public void Var_inside_calc_arithmetic_is_substituted()
    {
        var style = Compute(
            "div { --s: 64px; width: calc(100px - var(--s)); margin-left: calc(var(--s) * 2); padding-left: calc(var(--s) + 1px); }");
        style.Get(PropertyId.Width).Should().Be(Px(36));
        style.Get(PropertyId.MarginLeft).Should().Be(Px(128));
        style.Get(PropertyId.PaddingLeft).Should().Be(Px(65));
    }

    [SpecFact]
    public void Var_inside_min_max_and_clamp_is_substituted()
    {
        var style = Compute(
            "div { --s: 64px; width: min(var(--s), 500px); height: max(var(--s), 500px); min-width: clamp(10px, var(--s), 40px); }");
        style.Get(PropertyId.Width).Should().Be(Px(64));
        style.Get(PropertyId.Height).Should().Be(Px(500));
        style.Get(PropertyId.MinWidth).Should().Be(Px(40));
    }

    [SpecFact]
    public void Var_inside_calc_substitutes_tokens_before_the_expression_is_parsed()
    {
        // The substituted tokens join the expression, so `*` binds tighter than
        // the `+` that arrives from the custom property: 1px + (2px * 2).
        var style = Compute("div { --sum: 1px + 2px; width: calc(var(--sum) * 2); }");
        style.Get(PropertyId.Width).Should().Be(Px(5));
    }

    [SpecFact]
    public void Var_inside_calc_uses_fallback_when_property_undefined()
    {
        var style = Compute("div { --s: 3px; width: calc(var(--missing, 8px) * 2); height: calc(var(--missing, var(--s)) * 2); }");
        style.Get(PropertyId.Width).Should().Be(Px(16));
        style.Get(PropertyId.Height).Should().Be(Px(6));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#invalid-variables", section: "3.2")]
    [SpecFact]
    public void Undefined_var_inside_calc_makes_declaration_invalid_at_computed_value_time()
    {
        // width is not inherited and takes its initial value; letter-spacing is
        // inherited and takes the parent's value.
        var style = ComputeChild(
            "section { width: 200px; letter-spacing: 3px; } div { width: calc(var(--missing) * 2); letter-spacing: calc(var(--missing) * 2); }");
        style.Get(PropertyId.Width).Should().Be(new CssKeyword("auto"));
        style.Get(PropertyId.LetterSpacing).Should().Be(Px(3));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#variables-in-shorthands", section: "3.7")]
    [SpecFact]
    public void Var_inside_calc_in_a_shorthand_expands_after_substitution()
    {
        var style = Compute("div { --s: 64px; margin: calc(var(--s) * 2) auto; padding: calc(var(--s) + 1px); }");
        style.Get(PropertyId.MarginTop).Should().Be(Px(128));
        style.Get(PropertyId.MarginBottom).Should().Be(Px(128));
        style.Get(PropertyId.MarginLeft).Should().Be(new CssKeyword("auto"));
        style.Get(PropertyId.MarginRight).Should().Be(new CssKeyword("auto"));
        style.Get(PropertyId.PaddingLeft).Should().Be(Px(65));
    }

    [SpecFact]
    public void Custom_property_holding_a_math_function_is_substituted_inside_calc()
    {
        // The root font size is 16px: --b is max(1px, 1px) and --s is 64px, so
        // min(100px - 64px, 1140px) - 1px * 2 = 34px.
        var style = Compute(
            "div { --b: max(1px, .0625rem); --s: 4rem; width: calc(min(100px - var(--s), 71.25rem) - var(--b) * 2); }");
        style.Get(PropertyId.Width).Should().Be(Px(34));
    }

    [SpecFact]
    public void Custom_property_holding_calc_with_var_is_substituted()
    {
        var style = Compute(
            "div { --s: 64px; --double: calc(var(--s) * 2); width: var(--double); height: calc(var(--double) + 1px); }");
        style.Get(PropertyId.Width).Should().Be(Px(128));
        style.Get(PropertyId.Height).Should().Be(Px(129));
    }

    [SpecFact]
    public void Var_inside_calc_nested_in_another_function_is_substituted()
    {
        var style = Compute("div { --s: 64px; transform: translateX(calc(var(--s) * 2)); }");
        ComputedStyle.ToCssText(style.Get(PropertyId.Transform)).Should().Be("translate(128px, 0px)");
    }

    [Spec("css-env-1", "https://www.w3.org/TR/css-env-1/#env-function", section: "3")]
    [SpecFact]
    public void Env_inside_calc_uses_fallback_for_an_unknown_environment_variable()
    {
        var style = Compute("div { width: calc(env(--unknown-inset, 8px) * 2); height: calc(env(--unknown-inset) * 2); }");
        style.Get(PropertyId.Width).Should().Be(Px(16));
        style.Get(PropertyId.Height).Should().Be(new CssKeyword("auto"));
    }

    [Spec("css-env-1", "https://www.w3.org/TR/css-env-1/#safe-area-insets", section: "2.1")]
    [SpecFact]
    public void Env_substitutes_a_defined_variable_instead_of_its_fallback()
    {
        // A rectangular display has zero safe area insets, so the 20px fallback
        // is not used and calc() adds nothing to 16px.
        var style = Compute(
            "div { padding-left: env(safe-area-inset-left, 20px); padding-top: calc(env(safe-area-inset-top) + 16px); "
            + "margin: env(safe-area-max-inset-bottom) 8px; transform: translateX(env(safe-area-inset-right, 20px)); "
            + "width: calc(env(preferred-text-scale) * 30px); }");
        style.Get(PropertyId.PaddingLeft).Should().Be(Px(0));
        style.Get(PropertyId.PaddingTop).Should().Be(Px(16));
        style.Get(PropertyId.MarginTop).Should().Be(Px(0));
        style.Get(PropertyId.MarginRight).Should().Be(Px(8));
        ComputedStyle.ToCssText(style.Get(PropertyId.Transform)).Should().Be("translate(0px, 0px)");
        style.Get(PropertyId.Width).Should().Be(Px(30));
    }

    [Spec("css-env-1", "https://www.w3.org/TR/css-env-1/#env-function", section: "3")]
    [SpecFact]
    public void Env_uses_fallback_for_an_unknown_name_or_unmatched_indices()
    {
        // viewport-segment-* exist only when the viewport has two or more
        // segments, and a scalar variable with an index does not match.
        var style = Compute(
            "div { padding-left: env(--unknown-inset, 20px); padding-top: env(safe-area-inset-top 0, 7px); "
            + "margin: env(viewport-segment-width 0 0, 4px) 8px; transform: translateX(env(--unknown-inset, 5px)); }");
        style.Get(PropertyId.PaddingLeft).Should().Be(Px(20));
        style.Get(PropertyId.PaddingTop).Should().Be(Px(7));
        style.Get(PropertyId.MarginTop).Should().Be(Px(4));
        style.Get(PropertyId.MarginRight).Should().Be(Px(8));
        ComputedStyle.ToCssText(style.Get(PropertyId.Transform)).Should().Be("translate(5px, 0px)");
    }

    [Spec("css-env-1", "https://www.w3.org/TR/css-env-1/#env-function", section: "3")]
    [SpecFact]
    public void Unknown_env_without_fallback_makes_declaration_invalid_at_computed_value_time()
    {
        var style = ComputeChild(
            "section { width: 200px; letter-spacing: 3px; } "
            + "div { width: env(--unknown-inset); letter-spacing: env(--unknown-inset); margin: env(--unknown-inset) 8px; "
            + "transform: translateX(env(--unknown-inset)); }");
        style.Get(PropertyId.Width).Should().Be(new CssKeyword("auto"));
        style.Get(PropertyId.LetterSpacing).Should().Be(Px(3));
        style.Get(PropertyId.MarginRight).Should().Be(CssLength.Zero);
        style.Get(PropertyId.Transform).Should().Be(PropertyRegistry.InitialValue(PropertyId.Transform));
    }

    [Spec("css-values-5", "https://www.w3.org/TR/css-values-5/#attr-notation", section: "7.7")]
    [SpecFact]
    public void Attr_inside_calc_is_substituted()
    {
        var doc = new Document();
        var el = doc.CreateElement("div");
        el.SetAttribute("data-w", "20");
        doc.AppendChild(el);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            "div { width: calc(attr(data-w px) * 2); height: calc(attr(data-missing px, 5px) * 2); min-width: calc(attr(data-missing px) * 2); }"));
        var style = engine.Compute(el);
        style.Get(PropertyId.Width).Should().Be(Px(40));
        style.Get(PropertyId.Height).Should().Be(Px(10));
        style.Get(PropertyId.MinWidth).Should().Be(new CssKeyword("auto"));
    }

    [SpecFact]
    public void Var_inside_calc_inside_a_color_function_is_substituted()
    {
        var style = Compute(
            "div { --l: .5; color: hsl(0deg, 0%, calc(var(--l) * 100%)); background-color: hsl(0deg, 0%, calc(var(--missing, .25) * 100%)); border-left-color: rgb(255 0 0 / calc(var(--l) * 100%)); }");
        ComputedStyle.ToCssText(style.Get(PropertyId.Color)).Should().Be("rgb(128, 128, 128)");
        ComputedStyle.ToCssText(style.Get(PropertyId.BackgroundColor)).Should().Be("rgb(64, 64, 64)");
        ComputedStyle.ToCssText(style.Get(PropertyId.BorderLeftColor)).Should().Be("rgba(255, 0, 0, 0.5)");
    }

    [SpecFact]
    public void Var_as_a_color_function_channel_is_substituted()
    {
        var style = Compute(
            "div { --r: 255; --rgb: 0 0 255; --c: rgb(var(--r) 0 0); color: rgb(var(--r), 0, 0); background-color: rgb(var(--rgb) / 50%); border-left-color: var(--c); }");
        ComputedStyle.ToCssText(style.Get(PropertyId.Color)).Should().Be("rgb(255, 0, 0)");
        ComputedStyle.ToCssText(style.Get(PropertyId.BackgroundColor)).Should().Be("rgba(0, 0, 255, 0.5)");
        ComputedStyle.ToCssText(style.Get(PropertyId.BorderLeftColor)).Should().Be("rgb(255, 0, 0)");
    }

    [SpecFact]
    public void Var_inside_color_mix_and_relative_color_is_substituted()
    {
        var style = Compute(
            "div { --c: red; --b: 255; color: color-mix(in srgb, var(--c) 50%, blue); background-color: rgb(from var(--c) r g calc(b + 255)); border-left-color: rgb(from red r g calc(var(--b))); }");
        ComputedStyle.ToCssText(style.Get(PropertyId.Color)).Should().Be("color(srgb 0.5 0 0.5)");
        ComputedStyle.ToCssText(style.Get(PropertyId.BackgroundColor)).Should().Be("rgb(255, 0, 255)");
        ComputedStyle.ToCssText(style.Get(PropertyId.BorderLeftColor)).Should().Be("rgb(255, 0, 255)");
    }

    // The family names a font matcher sees: keywords and strings in order.
    private static List<CssValue> Families(ComputedStyle style)
        => style.Get(PropertyId.FontFamily) is CssValueList list ? [.. list.Values] : [style.Get(PropertyId.FontFamily)];

    [Spec("css-fonts-4", "https://www.w3.org/TR/css-fonts-4/#font-family-prop", section: "3.1")]
    [SpecFact]
    public void Var_supplies_a_font_family_list()
    {
        // Unquoted multi-word names stay one family and keep their case, as
        // they do when written literally.
        var style = Compute("div { --stack: \"Mona Sans\", Open Sans, SANS-SERIF; font-family: var(--stack); }");
        Families(style).Should().Equal(new CssString("Mona Sans"), new CssKeyword("Open Sans"), new CssKeyword("sans-serif"));
    }

    [Spec("css-fonts-4", "https://www.w3.org/TR/css-fonts-4/#font-family-prop", section: "3.1")]
    [SpecFact]
    public void Var_fallback_and_partial_var_supply_font_families()
    {
        var doc = new Document();
        var a = doc.CreateElement("p");
        var b = doc.CreateElement("p");
        a.SetAttribute("id", "a");
        doc.AppendChild(a);
        a.AppendChild(b);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            "#a { --rest: Arial, sans-serif; font-family: var(--missing, \"Segoe UI\", Helvetica, sans-serif); } "
            + "p p { font-family: \"Mona Sans\", var(--rest); }"));
        Families(engine.Compute(a)).Should().Equal(new CssString("Segoe UI"), new CssKeyword("Helvetica"), new CssKeyword("sans-serif"));
        Families(engine.Compute(b)).Should().Equal(new CssString("Mona Sans"), new CssKeyword("Arial"), new CssKeyword("sans-serif"));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#variables-in-shorthands", section: "3.7")]
    [SpecFact]
    public void Var_in_the_font_shorthand_supplies_the_family_list()
    {
        var style = Compute("div { --stack: \"Mona Sans\", Open Sans, sans-serif; font: 14px/1.5 var(--stack); }");
        style.Get(PropertyId.FontSize).Should().Be(Px(14));
        style.Get(PropertyId.LineHeight).Should().Be(new CssNumber(1.5));
        Families(style).Should().Equal(new CssString("Mona Sans"), new CssKeyword("Open Sans"), new CssKeyword("sans-serif"));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#invalid-variables", section: "3.2")]
    [SpecFact]
    public void Undefined_var_in_font_family_inherits_the_parent_family()
    {
        var style = ComputeChild("section { font-family: monospace; } div { font-family: var(--missing); }");
        Families(style).Should().Equal(new CssKeyword("monospace"));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#invalid-variables", section: "3.2")]
    [SpecFact]
    public void Undefined_var_inside_a_color_function_makes_declaration_invalid_at_computed_value_time()
    {
        // color is inherited and takes the parent's value; background-color is
        // not inherited and takes its initial value.
        var style = ComputeChild(
            "section { color: rgb(1, 2, 3); background-color: rgb(1, 2, 3); } div { color: hsl(0deg, 0%, calc(var(--missing) * 100%)); background-color: rgb(var(--missing), 0, 0); }");
        ComputedStyle.ToCssText(style.Get(PropertyId.Color)).Should().Be("rgb(1, 2, 3)");
        ComputedStyle.ToCssText(style.Get(PropertyId.BackgroundColor)).Should().Be("rgba(0, 0, 0, 0)");
    }

    [Spec("css-masking-1", "https://www.w3.org/TR/css-masking-1/#the-clip-path", section: "7")]
    [SpecFact]
    public void Var_inside_clip_path_computes_the_same_shape_as_the_literal()
    {
        var literal = Compute("div { clip-path: inset(4px 0 4px 0 round 3px); }").Get(PropertyId.ClipPath);
        literal.Should().BeOfType<CssClipPath>();
        Compute("div { --x: 4px; clip-path: inset(var(--x) 0 var(--x) 0 round 3px); }").Get(PropertyId.ClipPath)
            .Should().BeEquivalentTo(literal, options => options.PreferringRuntimeMemberTypes());
        Compute("div { --c: inset(4px 0 4px 0 round 3px); clip-path: var(--c); }").Get(PropertyId.ClipPath)
            .Should().BeEquivalentTo(literal, options => options.PreferringRuntimeMemberTypes());
    }

    [Spec("css-text-decor-3", "https://www.w3.org/TR/css-text-decor-3/#text-shadow-property", section: "4")]
    [SpecFact]
    public void Var_inside_text_shadow_computes_the_same_layers_as_the_literal()
    {
        var expected = new CssTextShadowLayer(100, 0, 0, new Starling.Css.Values.CssColor(255, 0, 0));
        Layers(Compute("div { text-shadow: 100px 0 0 #f00; }")).Should().Equal(expected);
        Layers(Compute("div { --o: 100px; text-shadow: var(--o) 0 0 #f00; }")).Should().Equal(expected);
        Layers(Compute("div { --s: 100px 0 0 #f00; text-shadow: var(--s); }")).Should().Equal(expected);
    }

    private static IReadOnlyList<CssTextShadowLayer> Layers(ComputedStyle style)
        => style.Get(PropertyId.TextShadow).Should().BeOfType<CssTextShadow>().Subject.Layers;

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#invalid-at-computed-value-time", section: "3.2")]
    [SpecFact]
    public void Substitution_that_fails_the_grammar_of_a_non_inherited_property_computes_to_its_initial_value()
    {
        var style = ComputeChild("section { mix-blend-mode: multiply; } div { --m: bogus; mix-blend-mode: var(--m); }");
        style.Get(PropertyId.MixBlendMode).Should().Be(new CssKeyword("normal"));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#invalid-at-computed-value-time", section: "3.2")]
    [SpecFact]
    public void Substitution_that_fails_the_grammar_of_inherited_properties_inherits_them()
    {
        // `font: bogus` is not a valid shorthand, so each inherited longhand
        // takes the parent's value.
        var style = ComputeChild("section { font: italic 20px serif; } div { --f: bogus; font: var(--f); }");
        style.Get(PropertyId.FontSize).Should().Be(Px(20));
        style.Get(PropertyId.FontStyle).Should().Be(new CssKeyword("italic"));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#using-variables", section: "3")]
    [SpecFact]
    public void Fallback_supplies_a_typed_value_when_the_variable_is_undefined()
    {
        var literal = Compute("div { clip-path: inset(4px 0 4px 0 round 3px); }").Get(PropertyId.ClipPath);
        Compute("div { clip-path: var(--missing, inset(4px 0 4px 0 round 3px)); }").Get(PropertyId.ClipPath)
            .Should().BeEquivalentTo(literal, options => options.PreferringRuntimeMemberTypes());
        Compute("div { --m: var(--missing, screen); mix-blend-mode: var(--m); }").Get(PropertyId.MixBlendMode)
            .Should().Be(new CssKeyword("screen"));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#cycles", section: "3.3")]
    [SpecFact]
    public void Reference_to_a_cyclic_variable_uses_the_fallback_or_is_invalid()
    {
        var style = ComputeChild(
            "section { mix-blend-mode: multiply; font-size: 20px; } "
            + "div { --a: var(--b); --b: var(--a); mix-blend-mode: var(--a, screen); font-size: var(--b); }");
        style.Get(PropertyId.MixBlendMode).Should().Be(new CssKeyword("screen"));
        style.Get(PropertyId.FontSize).Should().Be(Px(20));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#variables-in-shorthands", section: "3.7")]
    [SpecFact]
    public void Shorthand_built_from_variables_expands_after_substitution()
    {
        var style = Compute("div { --w: 3px; --s: dashed; --c: rgb(1, 2, 3); border: var(--w) var(--s) var(--c); }");
        style.Get(PropertyId.BorderTopWidth).Should().Be(Px(3));
        style.Get(PropertyId.BorderLeftStyle).Should().Be(new CssKeyword("dashed"));
        ComputedStyle.ToCssText(style.Get(PropertyId.BorderBottomColor)).Should().Be("rgb(1, 2, 3)");
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#defining-variables", section: "2")]
    [SpecFact]
    public void Custom_property_inherits_its_substituted_value()
    {
        // --b computes on section, where --a is 1px. The child's own --a does
        // not change the value the child inherits.
        var style = ComputeChild("section { --a: 1px; --b: var(--a); } div { --a: 2px; margin-left: var(--b); }");
        style.Get(PropertyId.MarginLeft).Should().Be(Px(1));
    }

    [Spec("css-values-5", "https://drafts.csswg.org/css-values-5/#resolve-property", section: "A")]
    [SpecFact]
    public void Substitution_that_yields_a_css_wide_keyword_applies_the_keyword()
    {
        var style = ComputeChild("section { mix-blend-mode: multiply; } div { mix-blend-mode: var(--missing, inherit); }");
        style.Get(PropertyId.MixBlendMode).Should().Be(new CssKeyword("multiply"));
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#serialize-a-css-value", section: "6.7.2")]
    [SpecFact]
    public void Value_awaiting_substitution_serializes_as_written()
    {
        var declaration = PropertyRegistry.Parse(new CssDeclaration("margin", new CssParser("var(--m, 1px) 2px").ParseComponentValueList()))
            .First(d => d.Id == PropertyId.MarginTop);
        ComputedStyle.ToCssText(declaration.Value).Should().Be("var(--m, 1px) 2px");
    }

    [Spec("css-values-5", "https://drafts.csswg.org/css-values-5/#attr-substitution", section: "8.7.1")]
    [SpecFact]
    public void Attr_substitutes_a_string_or_the_empty_string_when_missing()
    {
        var doc = new Document();
        var el = doc.CreateElement("div");
        el.SetAttribute("data-v", "hello");
        doc.AppendChild(el);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            "div::before { content: attr(data-v) \"-\" attr(data-missing); } div::after { content: attr(data-missing, \"fb\"); }"));
        var style = engine.Compute(el);
        engine.ComputePseudoElement(el, PseudoElement.Before, style)!.Get(PropertyId.Content)
            .Should().BeOfType<CssValueList>().Which.Values.Should().Equal(new CssString("hello"), new CssString("-"), new CssString(""));
        engine.ComputePseudoElement(el, PseudoElement.After, style)!.Get(PropertyId.Content)
            .Should().Be(new CssString("fb"));
    }
}
