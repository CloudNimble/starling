// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.Svg2;

[TestClass]
[Spec("svg2", "https://www.w3.org/TR/SVG2/styling.html#PresentationAttributes", section: "6.6")]
public sealed class PresentationAttributeTests
{
    private const string SvgNamespace = "http://www.w3.org/2000/svg";

    private static (StyleEngine Engine, Element Svg) Build(string css)
    {
        var doc = new Document();
        var svg = doc.CreateElementNS(SvgNamespace, "svg");
        doc.AppendChild(svg);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return (engine, svg);
    }

    private static Element Child(Element parent, string name, params (string Name, string Value)[] attributes)
    {
        var child = parent.OwnerDocument!.CreateElementNS(SvgNamespace, name);
        foreach (var (attribute, value) in attributes)
        {
            child.SetAttribute(attribute, value);
        }

        parent.AppendChild(child);
        return child;
    }

    [SpecFact]
    public void Fill_set_by_a_class_rule_resolves_var()
    {
        var (engine, svg) = Build(":root { --purple: #b870ff } .p { fill: var(--purple) }");
        var path = Child(svg, "path", ("class", "p"));

        engine.Compute(path).GetColor(PropertyId.Fill).Should().Be(new Starling.Css.Values.CssColor(184, 112, 255));
        engine.Compute(svg).GetColor(PropertyId.Fill).Should().Be(Starling.Css.Values.CssColor.Black, "the initial fill is black");
    }

    [SpecFact]
    public void Presentation_attributes_resolve_var_and_lose_to_author_rules()
    {
        var (engine, svg) = Build(":root { --canvas: #f2f5f3; --border: #d1d9e0 } .grid { stroke-width: .5px }");
        var rect = Child(svg, "rect", ("fill", "var(--canvas)"));
        var stop = Child(svg, "stop", ("stop-color", "var(--canvas)"));
        var grid = Child(svg, "path", ("class", "grid"), ("stroke", "var(--border)"), ("stroke-width", "3"));

        engine.Compute(rect).GetColor(PropertyId.Fill).Should().Be(new Starling.Css.Values.CssColor(242, 245, 243));
        engine.Compute(stop).GetColor(PropertyId.StopColor).Should().Be(new Starling.Css.Values.CssColor(242, 245, 243));
        engine.Compute(grid).GetColor(PropertyId.Stroke).Should().Be(new Starling.Css.Values.CssColor(209, 217, 224));
        engine.Compute(grid).Get(PropertyId.StrokeWidth).Should().Be(new Starling.Css.Values.CssLength(0.5, Starling.Css.Values.CssLengthUnit.Px),
            "a zero-specificity attribute loses to the .grid rule");
    }

    [SpecFact]
    public void Presentation_attribute_on_an_html_element_is_ignored()
    {
        var (engine, svg) = Build(string.Empty);
        var div = svg.OwnerDocument!.CreateElement("div");
        div.SetAttribute("fill", "#ff0000");
        svg.AppendChild(div);

        engine.Compute(div).GetColor(PropertyId.Fill).Should().Be(Starling.Css.Values.CssColor.Black);
    }

    [SpecFact]
    public void A_presentation_attribute_write_restyles_a_retained_cascade()
    {
        var (engine, svg) = Build("");
        var group = Child(svg, "g", ("fill", "rgb(255, 0, 0)"));
        var rect = Child(group, "rect");
        var stop = Child(svg, "stop", ("stop-color", "rgb(255, 0, 0)"));
        var document = svg.OwnerDocument!;
        var cache = new CascadeCache();
        document.TryDrainStyleChanges(out _);
        engine.PrecomputeTree(svg, cache);
        var inputs = engine.CaptureRuleInputs();

        group.SetAttribute("fill", "rgb(0, 0, 255)");
        stop.SetAttribute("stop-color", "rgb(0, 128, 0)");
        var complete = document.TryDrainStyleChanges(out var changes);
        engine.InvalidateSince(cache, document, inputs, complete, changes);
        engine.PrecomputeTree(svg, cache);

        engine.Compute(group, context: null, cache).GetPropertyValue("fill").Should().Be("rgb(0, 0, 255)");
        engine.Compute(rect, context: null, cache).GetPropertyValue("fill").Should().Be("rgb(0, 0, 255)", "fill inherits");
        engine.Compute(stop, context: null, cache).GetPropertyValue("stop-color").Should().Be("rgb(0, 128, 0)");
    }
}
