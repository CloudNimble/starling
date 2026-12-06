// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common;
using Starling.Common.Encoding;
using Starling.Dom;
using Starling.Spec;

namespace Starling.Html.Tests;

/// <summary>Every parser gives an element the <c>is</c> value of its markup,
/// as "create an element for a token" does.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/parsing.html#create-an-element-for-the-token", "13.2.6.1")]
public sealed class ParserIsValueTests
{
    [SpecFact]
    public void The_minimal_parser_sets_the_is_value_from_the_is_attribute()
    {
        var document = MinimalHtmlParser.Parse("<body><button is=x-button id=b>b</button><p id=p>p</p></body>");

        Element(document, "b").IsValue.Should().Be("x-button");
        Element(document, "p").IsValue.Should().BeNull();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/xhtml.html#parsing-xhtml-documents", "13.3")]
    public void The_xml_frame_parser_sets_the_is_value_from_the_is_attribute()
    {
        var document = NavigatedDocuments.Create(new NavigationContent.Xml(new DecodedHtml(
            """<html xmlns="http://www.w3.org/1999/xhtml"><body><button is="x-button" id="b">b</button></body></html>""", "UTF-8"),
            "application/xhtml+xml"), "http://example.test/", scriptingEnabled: true);

        Element(document, "b").IsValue.Should().Be("x-button");
    }

    private static Element Element(Document document, string id)
        => document.DescendantElements().Single(e => e.GetAttribute("id") == id);
}
