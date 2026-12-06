// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Animations;
using Starling.Css.Cascade;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssBackgrounds3;

/// <summary>
/// <see href="https://www.w3.org/TR/css-backgrounds-3/#border-images">CSS Backgrounds 3 §6</see>:
/// the <c>border-image</c> shorthand, its longhands, their computed values and
/// their interpolation.
/// </summary>
[TestClass]
[Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-images", section: "6")]
public sealed class BorderImageTests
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

    private static string Resolved(string declarations, string property)
    {
        var style = Compute(declarations);
        return new ComputedStyleDeclaration(name => style.GetResolvedPropertyValue(name, null, null)).GetPropertyValue(property);
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-image-source", section: "6.2")]
    [SpecFact]
    public void Longhands_compute_to_their_initial_values()
    {
        Resolved("", "border-image-source").Should().Be("none");
        Resolved("", "border-image-slice").Should().Be("100%");
        Resolved("", "border-image-width").Should().Be("1");
        Resolved("", "border-image-outset").Should().Be("0");
        Resolved("", "border-image-repeat").Should().Be("stretch");
        Compute("").BorderImage.Should().BeNull();
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-image", section: "6.7")]
    [SpecFact]
    public void Shorthand_sets_every_longhand()
    {
        const string css = "border-image: url(frame.png) 10% 20 fill / 2em auto / 3px 1 round space;";

        Resolved(css, "border-image-source").Should().Be("url(\"frame.png\")");
        Resolved(css, "border-image-slice").Should().Be("10% 20 fill");
        Resolved(css, "border-image-width").Should().Be("20px auto");
        Resolved(css, "border-image-outset").Should().Be("3px 1");
        Resolved(css, "border-image-repeat").Should().Be("round space");
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-image", section: "6.7")]
    [SpecFact]
    public void Gradient_with_a_single_slice_resolves_to_a_typed_border_image()
    {
        var image = Compute("border-image: linear-gradient(90deg, red, blue) 1;").BorderImage;

        image.Should().NotBeNull();
        image!.Source.Should().BeOfType<BackgroundImage.Gradient>();
        image.Slice.Fill.Should().BeFalse();
        image.Slice.Sides.Top.Should().Be(BorderImageNumberOrPercentage.Number(1));
        image.Slice.Sides.Left.Should().Be(BorderImageNumberOrPercentage.Number(1));
        image.Width.Top.Should().Be(BorderImageWidthValue.Number(1));
        image.Repeat.Should().Be(new BorderImageRepeat(BorderImageRepeatStyle.Stretch, BorderImageRepeatStyle.Stretch));
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-image", section: "6.7")]
    [SpecFact]
    public void Shorthand_with_a_custom_property_source_resolves_after_substitution()
    {
        var image = Compute("--g: linear-gradient(red, blue); border-image: var(--g) 1;").BorderImage;

        image.Should().NotBeNull();
        image!.Source.Should().BeOfType<BackgroundImage.Gradient>();
        image.Slice.Sides.Top.Should().Be(BorderImageNumberOrPercentage.Number(1));
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-image-slice", section: "6.3")]
    [SpecFact]
    public void Four_equal_slices_serialize_in_the_shortest_form()
    {
        Resolved("border-image-slice: 10 10 10 10;", "border-image-slice").Should().Be("10");
        Resolved("border-image-slice: fill 5 6;", "border-image-slice").Should().Be("5 6 fill");
        Resolved("border-image-width: 1 2 1 2;", "border-image-width").Should().Be("1 2");
        Resolved("border-image-repeat: repeat repeat;", "border-image-repeat").Should().Be("repeat");
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-image-slice", section: "6.3")]
    [SpecFact]
    public void Invalid_values_drop_the_declaration()
    {
        Resolved("border-image-slice: 10; border-image-slice: -1;", "border-image-slice").Should().Be("10");
        Resolved("border-image-width: 2; border-image-width: 1 2 3 4 5;", "border-image-width").Should().Be("2");
        Resolved("border-image-outset: 2px; border-image-outset: 10%;", "border-image-outset").Should().Be("2px");
        Resolved("border-image-repeat: round; border-image-repeat: no-repeat;", "border-image-repeat").Should().Be("round");
        Resolved("border-image: url(a.png) 5; border-image: url(a.png) url(b.png);", "border-image-slice").Should().Be("5");
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-shorthand", section: "4.4")]
    [SpecFact]
    public void Border_shorthand_resets_the_border_image()
    {
        const string css = "border-image: url(a.png) 5 / 2 / 1 round; border: 2px solid red;";

        Resolved(css, "border-image-source").Should().Be("none");
        Resolved(css, "border-image-slice").Should().Be("100%");
        Resolved(css, "border-image-width").Should().Be("1");
        Resolved(css, "border-image-outset").Should().Be("0");
        Resolved(css, "border-image-repeat").Should().Be("stretch");
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-image-slice", section: "6.3")]
    [SpecFact]
    public void Slice_width_and_outset_interpolate_per_side_and_source_and_repeat_switch_discretely()
    {
        var from = Compute("border-image: url(a.png) 10 / 1 / 0px stretch;");
        var to = Compute("border-image: url(b.png) 30 / 3 / 10px round;");

        Interpolator.IsAnimatable(PropertyId.BorderImageSlice).Should().BeTrue();
        ComputedStyle.ToCssText(Interpolator.Interpolate(PropertyId.BorderImageSlice, from.Get(PropertyId.BorderImageSlice), to.Get(PropertyId.BorderImageSlice), 0.5))
            .Should().Be("20");
        ComputedStyle.ToCssText(Interpolator.Interpolate(PropertyId.BorderImageWidth, from.Get(PropertyId.BorderImageWidth), to.Get(PropertyId.BorderImageWidth), 0.5))
            .Should().Be("2");
        ComputedStyle.ToCssText(Interpolator.Interpolate(PropertyId.BorderImageOutset, from.Get(PropertyId.BorderImageOutset), to.Get(PropertyId.BorderImageOutset), 0.5))
            .Should().Be("5px");
        Interpolator.Interpolate(PropertyId.BorderImageRepeat, from.Get(PropertyId.BorderImageRepeat), to.Get(PropertyId.BorderImageRepeat), 0.25)
            .Should().Be(from.Get(PropertyId.BorderImageRepeat));
        Interpolator.Interpolate(PropertyId.BorderImageSource, from.Get(PropertyId.BorderImageSource), to.Get(PropertyId.BorderImageSource), 0.75)
            .Should().Be(to.Get(PropertyId.BorderImageSource));
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#border-image-slice", section: "6.3")]
    [SpecFact]
    public void Slices_with_different_fill_switch_discretely()
    {
        var from = Compute("border-image-slice: 10;").Get(PropertyId.BorderImageSlice);
        var to = Compute("border-image-slice: 30 fill;").Get(PropertyId.BorderImageSlice);

        Interpolator.Interpolate(PropertyId.BorderImageSlice, from, to, 0.25).Should().Be(from);
    }
}
