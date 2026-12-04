// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;

namespace Starling.Dom.Tests;

[TestClass]
public sealed class AttributeRenderingInvalidationTests
{
    private const string SvgNamespace = "http://www.w3.org/2000/svg";

    private static (Document Doc, Element Div) MakeTree()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var div = doc.CreateElement("div");
        html.AppendChild(div);
        return (doc, div);
    }

    [TestMethod]
    [DataRow("class")]
    [DataRow("id")]
    [DataRow("style")]
    [DataRow("hidden")]
    [DataRow("open")]
    [DataRow("lang")]
    [DataRow("dir")]
    [DataRow("contenteditable")]
    [DataRow("href")]
    [DataRow("rel")]
    [DataRow("media")]
    [DataRow("src")]
    [DataRow("srcset")]
    [DataRow("sizes")]
    [DataRow("width")]
    [DataRow("height")]
    [DataRow("alt")]
    [DataRow("title")]
    [DataRow("aria-label")]
    [DataRow("type")]
    [DataRow("value")]
    [DataRow("checked")]
    [DataRow("selected")]
    [DataRow("disabled")]
    [DataRow("readonly")]
    [DataRow("required")]
    [DataRow("placeholder")]
    [DataRow("multiple")]
    [DataRow("size")]
    [DataRow("start")]
    [DataRow("colspan")]
    [DataRow("rowspan")]
    [DataRow("CLASS")]
    public void Write_to_an_attribute_the_engine_reads_invalidates_layout_and_frame(string attribute)
    {
        var (doc, div) = MakeTree();
        var layout = doc.LayoutInvalidationVersion;
        var frame = doc.RenderInvalidationVersion;

        div.SetAttribute(attribute, "x");

        doc.LayoutInvalidationVersion.Should().NotBe(layout);
        doc.RenderInvalidationVersion.Should().NotBe(frame);
    }

    [TestMethod]
    [DataRow("data-count")]
    [DataRow("data-reactid")]
    [DataRow("aria-valuenow")]
    [DataRow("aria-labelledby")]
    [DataRow("role")]
    [DataRow("tabindex")]
    [DataRow("jsname")]
    [DataRow("x-bookkeeping")]
    public void Write_to_an_attribute_nothing_reads_invalidates_neither_but_stays_observable(string attribute)
    {
        var (doc, div) = MakeTree();
        var layout = doc.LayoutInvalidationVersion;
        var frame = doc.RenderInvalidationVersion;
        var mutation = doc.MutationVersion;

        div.SetAttribute(attribute, "1");
        div.SetAttribute(attribute, "2");
        div.RemoveAttribute(attribute);

        doc.LayoutInvalidationVersion.Should().Be(layout);
        doc.RenderInvalidationVersion.Should().Be(frame);
        doc.MutationVersion.Should().NotBe(mutation);
    }

    [TestMethod]
    public void Write_to_a_style_referenced_attribute_invalidates_layout_and_frame()
    {
        var (doc, div) = MakeTree();
        div.SetAttribute("data-state", "closed");
        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        doc.StyleReferencedAttributes = referenced;
        var layout = doc.LayoutInvalidationVersion;
        var frame = doc.RenderInvalidationVersion;

        div.SetAttribute("data-state", "open");
        doc.LayoutInvalidationVersion.Should().Be(layout, "no style reads data-state yet");
        doc.RenderInvalidationVersion.Should().Be(frame);

        referenced.Add("data-state");
        div.SetAttribute("data-state", "closed");
        doc.LayoutInvalidationVersion.Should().NotBe(layout, "a style that appeared later reads data-state");
        doc.RenderInvalidationVersion.Should().NotBe(frame);

        layout = doc.LayoutInvalidationVersion;
        frame = doc.RenderInvalidationVersion;
        div.RemoveAttribute("data-state");
        doc.LayoutInvalidationVersion.Should().NotBe(layout, "removal changes a presence selector's match");
        doc.RenderInvalidationVersion.Should().NotBe(frame);
    }

    [TestMethod]
    public void Any_attribute_inside_an_inline_svg_invalidates()
    {
        var (doc, div) = MakeTree();
        var svg = doc.CreateElementNS(SvgNamespace, "svg");
        var circle = doc.CreateElementNS(SvgNamespace, "circle");
        var foreign = doc.CreateElementNS(SvgNamespace, "foreignObject");
        var nested = doc.CreateElement("p");
        div.AppendChild(svg);
        svg.AppendChild(circle);
        svg.AppendChild(foreign);
        foreign.AppendChild(nested);

        foreach (var (element, attribute) in new[] { (svg, "viewBox"), (circle, "r"), (circle, "data-series"), (nested, "data-note") })
        {
            var layout = doc.LayoutInvalidationVersion;
            var frame = doc.RenderInvalidationVersion;

            element.SetAttribute(attribute, "5");

            doc.LayoutInvalidationVersion.Should().NotBe(layout, $"{attribute} is serialized into the painted svg");
            doc.RenderInvalidationVersion.Should().NotBe(frame);
        }
    }
}
