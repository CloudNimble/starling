// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom.Svg;
using Starling.Spec;

namespace Starling.Dom.Tests;

[TestClass]
[Spec("svg2", "https://svgwg.org/svg2-draft/types.html#BasicDataTypes", "4.2")]
public sealed class SvgValueTests
{
    private const string Svg = SvgElement.SvgNamespace;

    [SpecFact]
    [DataRow("10", 10f, SvgLengthUnit.Number)]
    [DataRow(" 1.5e1px ", 15f, SvgLengthUnit.Px)]
    [DataRow("-.5EM", -0.5f, SvgLengthUnit.Ems)]
    [DataRow("50%", 50f, SvgLengthUnit.Percentage)]
    [DataRow("2In", 2f, SvgLengthUnit.In)]
    [DataRow("3pc", 3f, SvgLengthUnit.Pc)]
    public void Lengths_parse_with_their_units(string text, float number, SvgLengthUnit unit)
    {
        SvgValueParser.TryParseLength(text, out var value).Should().BeTrue();
        value.Should().Be(new SvgLengthValue(number, unit));
    }

    [SpecFact]
    [DataRow("")]
    [DataRow("px")]
    [DataRow("10 px")]
    [DataRow("10vw")]
    [DataRow("1e5000")]
    [DataRow("10,")]
    [DataRow("1e")]
    public void Invalid_lengths_do_not_parse(string text) =>
        SvgValueParser.TryParseLength(text, out _).Should().BeFalse();

    [SpecFact]
    [DataRow("90", 90f, SvgAngleUnit.Unspecified)]
    [DataRow("1rad", 1f, SvgAngleUnit.Rad)]
    [DataRow("100grad", 100f, SvgAngleUnit.Grad)]
    [DataRow("45DEG", 45f, SvgAngleUnit.Deg)]
    public void Angles_parse_with_their_units(string text, float number, SvgAngleUnit unit)
    {
        SvgValueParser.TryParseAngle(text, out var value).Should().BeTrue();
        value.Should().Be(new SvgAngleValue(number, unit));
    }

    [SpecFact]
    public void Lists_take_comma_or_whitespace_separators()
    {
        SvgValueParser.ParseNumberList("1, 2 3\t,4").Should().Equal(1f, 2f, 3f, 4f);
        SvgValueParser.ParseNumberList("1,,2").Should().BeNull();
        SvgValueParser.ParseNumberList("1 2,").Should().BeNull();
        SvgValueParser.ParseLengthList("1px 2%").Should().Equal(new SvgLengthValue(1, SvgLengthUnit.Px), SvgLengthValue.Percent(2));
    }

    [SpecFact]
    public void Number_lists_of_hostile_length_parse_without_recursion()
    {
        string text = string.Join(' ', Enumerable.Repeat("1.5", 200_000));
        SvgValueParser.ParseNumberList(text).Should().HaveCount(200_000);
    }

    [SpecFact]
    public void Values_serialize_with_their_units()
    {
        new SvgLengthValue(2.5f, SvgLengthUnit.Cm).Serialize().Should().Be("2.5cm");
        SvgLengthValue.Zero.Serialize().Should().Be("0");
        new SvgAngleValue(-90, SvgAngleUnit.Deg).Serialize().Should().Be("-90deg");
    }

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/struct.html#SVGElementTypes", "4.3.3")]
    public void Every_element_interface_local_name_creates_its_own_type()
    {
        var doc = new Document();
        foreach (string localName in SvgElement.InterfaceLocalNames)
        {
            var element = doc.CreateElementNS(Svg, localName);
            element.GetType().Should().NotBe(typeof(SvgElement), localName);
            element.GetType().Name.Should().BeEquivalentTo("Svg" + localName + "Element", localName);
            element.LocalName.Should().Be(localName);
        }

        SvgElement.InterfaceLocalNames.Should().HaveCount(32);
        doc.CreateElementNS(Svg, "feBlend").GetType().Should().Be(typeof(SvgElement));
        doc.CreateElementNS(Svg, "Rect").GetType().Should().Be(typeof(SvgElement));
    }

    [SpecFact]
    public void Every_creation_path_builds_the_interface_type()
    {
        var doc = new Document();
        doc.CreateElement("circle", Svg).Should().BeOfType<SvgCircleElement>();
        doc.CreateElementNS(Svg, "s:rect").Should().BeOfType<SvgRectElement>().Which.Prefix.Should().Be("s");
        var detached = Element.CreateNamespaced(Svg, "path");
        detached.Should().BeOfType<SvgPathElement>();
        detached.CloneNode(false).Should().BeOfType<SvgPathElement>();
        doc.CreateElementNS(Svg, "g").CloneNode(false).Should().BeOfType<SvgGElement>();
    }

    [SpecFact]
    public void The_tag_name_constructor_cannot_make_an_untyped_svg_element()
    {
        var construct = () => new Element("rect", Svg);
        construct.Should().Throw<ArgumentException>();
    }

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/coords.html#PreserveAspectRatioAttribute", "8.8")]
    [DataRow(null, 6, 1)]
    [DataRow("none", 1, 1)]
    [DataRow("xMaxYMax slice", 10, 2)]
    [DataRow("  xMinYMid   meet ", 5, 1)]
    [DataRow("xMinYMidmeet", 6, 1)]
    [DataRow("xminymin", 6, 1)]
    [DataRow("xMinYMin slice extra", 6, 1)]
    public void PreserveAspectRatio_reads_alignment_and_meet_or_slice(string? text, int align, int meetOrSlice)
    {
        var svg = (SvgSvgElement)new Document().CreateElementNS(Svg, "svg");
        if (text is not null)
        {
            svg.SetAttributeNS(null, "preserveAspectRatio", text);
        }

        svg.PreserveAspectRatio.BaseVal.Align.Should().Be(align);
        svg.PreserveAspectRatio.AnimVal.MeetOrSlice.Should().Be(meetOrSlice);
    }

    [SpecFact]
    public void Viewport_size_needs_an_absolute_size_or_a_viewBox()
    {
        var doc = new Document();
        var svg = doc.CreateElementNS(Svg, "svg");
        var rect = doc.CreateElementNS(Svg, "rect");
        svg.AppendChild(rect);
        SvgViewport.Size(rect).Should().BeNull();
        svg.SetAttributeNS(null, "width", "1in");
        svg.SetAttributeNS(null, "height", "50");
        SvgViewport.Size(rect).Should().Be((96d, 50d));
        svg.SetAttributeNS(null, "viewBox", "0 0 10 20");
        SvgViewport.Size(rect).Should().Be((10d, 20d));
        svg.SetAttributeNS(null, "viewBox", "0 0 -1 20");
        SvgViewport.Size(rect).Should().Be((96d, 50d));
    }
}
