// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssBackgrounds3;

/// <summary>
/// <see href="https://www.w3.org/TR/css-backgrounds-3/#layering">CSS Backgrounds 3 §3.1</see>:
/// the layered <c>background-*</c> longhands resolve to one typed layer per
/// image, and <c>getComputedStyle</c> serializes their computed values.
/// </summary>
[TestClass]
[Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/", section: "3")]
public sealed class BackgroundLayerTests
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

    private static BackgroundPositionAxis Px(BackgroundEdge edge, double px) => new(edge, LinearLengthPercentage.Length(px));

    private static BackgroundPositionAxis Percent(BackgroundEdge edge, double percent) => new(edge, LinearLengthPercentage.Percentage(percent));

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#background", section: "3.10")]
    [SpecFact]
    public void Shorthand_layers_keep_their_own_position_and_size()
    {
        var layers = Compute("background: url(a.png) left / 10px, url(b.png) right").BackgroundLayers;

        layers.Should().HaveCount(2);
        layers[0].Position.Should().Be(new BackgroundPosition(Percent(BackgroundEdge.Start, 0), BackgroundPositionAxis.Center));
        layers[0].Size.Should().Be(new BackgroundSize.Explicit(new BackgroundSizeAxis(LinearLengthPercentage.Length(10)), BackgroundSizeAxis.Auto));
        layers[1].Position.Should().Be(new BackgroundPosition(Percent(BackgroundEdge.End, 0), BackgroundPositionAxis.Center));
        layers[1].Size.Should().Be(BackgroundSize.Initial);
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#layering", section: "3.1")]
    [SpecFact]
    public void Shorter_longhand_lists_repeat_across_the_image_layers()
    {
        var layers = Compute("background-image: linear-gradient(red, blue), linear-gradient(blue, red); background-size: 20px 20px; background-repeat: no-repeat, repeat-x").BackgroundLayers;

        layers.Should().HaveCount(2);
        var square = new BackgroundSize.Explicit(new BackgroundSizeAxis(LinearLengthPercentage.Length(20)), new BackgroundSizeAxis(LinearLengthPercentage.Length(20)));
        layers[0].Size.Should().Be(square);
        layers[1].Size.Should().Be(square);
        layers[0].Repeat.Should().Be(new BackgroundRepeat(BackgroundRepeatStyle.NoRepeat, BackgroundRepeatStyle.NoRepeat));
        layers[1].Repeat.Should().Be(new BackgroundRepeat(BackgroundRepeatStyle.Repeat, BackgroundRepeatStyle.NoRepeat));
        layers[0].Image.Should().BeOfType<BackgroundImage.Gradient>();
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#background-position", section: "3.6")]
    [SpecFact]
    public void Position_resolves_every_value_form()
    {
        static BackgroundPosition Position(string value)
            => Compute("background-image: url(a.png); background-position: " + value).BackgroundLayers[0].Position;

        Position("center").Should().Be(new BackgroundPosition(BackgroundPositionAxis.Center, BackgroundPositionAxis.Center));
        Position("top").Should().Be(new BackgroundPosition(BackgroundPositionAxis.Center, Percent(BackgroundEdge.Start, 0)));
        Position("25% 2em").Should().Be(new BackgroundPosition(Percent(BackgroundEdge.Start, 25), Px(BackgroundEdge.Start, 20)));
        Position("bottom right").Should().Be(new BackgroundPosition(Percent(BackgroundEdge.End, 0), Percent(BackgroundEdge.End, 0)));
        Position("right 10px bottom").Should().Be(new BackgroundPosition(Px(BackgroundEdge.End, 10), Percent(BackgroundEdge.End, 0)));
        Position("center top 5px").Should().Be(new BackgroundPosition(BackgroundPositionAxis.Center, Px(BackgroundEdge.Start, 5)));
        Position("bottom 10% right 3px").Should().Be(new BackgroundPosition(Px(BackgroundEdge.End, 3), Percent(BackgroundEdge.End, 10)));
        Position("calc(50% - 10px) 0").Should().Be(new BackgroundPosition(
            new BackgroundPositionAxis(BackgroundEdge.Start, LinearLengthPercentage.Sum(-10, 50)), Px(BackgroundEdge.Start, 0)));
    }

    [Spec("css-backgrounds-4", "https://www.w3.org/TR/css-backgrounds-4/#background-position-longhands", section: "3.4")]
    [SpecFact]
    public void Position_longhands_override_one_axis_of_the_shorthand()
    {
        var layer = Compute("background-image: url(a.png); background-position: 10px 20px; background-position-x: right 4px").BackgroundLayers[0];

        layer.Position.Should().Be(new BackgroundPosition(Px(BackgroundEdge.End, 4), Px(BackgroundEdge.Start, 20)));
    }

    [Spec("css-backgrounds-3", "https://www.w3.org/TR/css-backgrounds-3/#background-position", section: "3.6")]
    [SpecFact]
    public void Computed_position_is_a_length_percentage_pair_per_layer()
    {
        Resolved("background-position: center", "background-position").Should().Be("50% 50%");
        Resolved("background-position: right 10px bottom, left 2em top", "background-position").Should().Be("calc(100% - 10px) 100%, 20px 0%");
        Resolved("background-position: 25% 75%", "background-position-x").Should().Be("25%");
        Resolved(string.Empty, "background-position").Should().Be("0% 0%");
    }

    [SpecFact]
    public void Computed_layered_longhands_serialize_as_comma_lists()
    {
        Resolved("background-image: url(a.png), linear-gradient(red, blue)", "background-image")
            .Should().Be("url(\"a.png\"), linear-gradient(rgb(255, 0, 0), rgb(0, 0, 255))");
        Resolved("background-size: 2em, auto 50%, cover", "background-size").Should().Be("20px, auto 50%, cover");
        Resolved("background-repeat: repeat no-repeat, space", "background-repeat").Should().Be("repeat-x, space");
        Resolved("background: url(a.png) fixed content-box, url(b.png) local", "background-attachment").Should().Be("fixed, local");
        Resolved("background: url(a.png) fixed content-box, url(b.png) local", "background-origin").Should().Be("content-box, padding-box");
        Resolved("background: url(a.png) fixed content-box, url(b.png) local", "background-clip").Should().Be("content-box, border-box");
    }

    [Spec("css-images-4", "https://www.w3.org/TR/css-images-4/#image-set-notation", section: "2.4")]
    [SpecFact]
    public void Image_set_picks_the_option_for_the_device_scale_and_supported_type()
    {
        var image = Compute("""background-image: image-set(url(a.png) 1x, url(b.png) 2x, url(c.avif) type("image/avif") 3x)""").BackgroundLayers[0].Image;
        var options = image.Should().BeOfType<BackgroundImage.ImageSet>().Subject.Options;

        CssBackground.SelectImageSetOption(options, 1, _ => true).Should().Be(new BackgroundImage.Url("a.png", 1));
        CssBackground.SelectImageSetOption(options, 1.5, _ => true).Should().Be(new BackgroundImage.Url("b.png", 2));
        CssBackground.SelectImageSetOption(options, 3, _ => true).Should().Be(new BackgroundImage.Url("c.avif", 3));
        CssBackground.SelectImageSetOption(options, 3, type => type != "image/avif").Should().Be(new BackgroundImage.Url("b.png", 2));
    }
}
