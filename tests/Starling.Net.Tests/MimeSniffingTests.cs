// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Net.Tests;

[TestClass]
public sealed class MimeSniffingTests
{
    private const string ComputedType = "https://mimesniff.spec.whatwg.org/#mime-type-sniffing-algorithm";
    private const string UnknownType = "https://mimesniff.spec.whatwg.org/#rules-for-identifying-an-unknown-mime-type";

    [SpecFact]
    [Spec("mimesniff", UnknownType, "7.1")]
    [DataRow("  <html><body>", "text/html")]
    [DataRow("<!doctype html>", "text/html")]
    [DataRow("<!-- c -->", "text/html")]
    [DataRow("<!--c-->", "text/html")]
    [DataRow("<p>x", "text/html")]
    [DataRow("<?xml version='1.0'?><r/>", "text/xml")]
    [DataRow("%PDF-1.7", "application/pdf")]
    [DataRow("plain words", "text/plain")]
    public void An_untyped_body_is_identified_from_its_bytes(string body, string essence)
    {
        MimeSniffing.ComputedType(null, noSniff: false, Encoding.ASCII.GetBytes(body)).Essence.Should().Be(essence);
    }

    [SpecFact]
    [Spec("mimesniff", UnknownType, "7.1")]
    public void Html_patterns_need_a_tag_terminating_byte()
    {
        MimeSniffing.ComputedType(null, noSniff: false, "<pre>"u8).Essence.Should().Be("text/plain");
    }

    [SpecFact]
    [Spec("mimesniff", UnknownType, "7.1")]
    public void An_untyped_binary_body_is_octet_stream_and_images_are_recognised()
    {
        MimeSniffing.ComputedType(null, noSniff: false, [0x00, 0x01, 0x02]).Essence.Should().Be("application/octet-stream");
        MimeSniffing.ComputedType(null, noSniff: false, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]).Essence.Should().Be("image/png");
        MimeSniffing.ComputedType(null, noSniff: false, "GIF89a"u8).Essence.Should().Be("image/gif");
    }

    [SpecFact]
    [Spec("mimesniff", ComputedType, "7.1")]
    public void Nosniff_stops_an_untyped_body_from_becoming_html()
    {
        MimeSniffing.ComputedType(null, noSniff: true, "<html>"u8).Essence.Should().Be("text/plain");
    }

    [SpecFact]
    [Spec("mimesniff", ComputedType, "7.1")]
    public void A_supplied_type_wins_over_html_looking_bytes()
    {
        MimeSniffing.ComputedType("application/json", noSniff: false, "<html>"u8).Essence.Should().Be("application/json");
    }

    [SpecFact]
    [Spec("mimesniff", ComputedType, "7.1")]
    public void A_text_plain_label_on_binary_bytes_is_octet_stream_unless_nosniff()
    {
        byte[] binary = [0x00, 0x01, 0x02];

        MimeSniffing.ComputedType("text/plain", noSniff: false, binary).Essence.Should().Be("application/octet-stream");
        MimeSniffing.ComputedType("text/plain; charset=utf-8", noSniff: false, binary).Essence.Should().Be("text/plain");
        MimeSniffing.ComputedType("text/plain", noSniff: true, binary).Essence.Should().Be("text/plain");
        MimeSniffing.ComputedType("text/plain", noSniff: false, [0xFF, 0xFE, 0x41, 0x00]).Essence.Should().Be("text/plain");
    }

    [SpecFact]
    [Spec("mimesniff", ComputedType, "7.1")]
    public void An_image_label_takes_the_type_the_bytes_show()
    {
        MimeSniffing.ComputedType("image/png", noSniff: false, [0xFF, 0xD8, 0xFF, 0xE0]).Essence.Should().Be("image/jpeg");
    }

    [SpecFact]
    [Spec("mimesniff", "https://mimesniff.spec.whatwg.org/#mime-type-groups", "4.6")]
    [DataRow("application/xhtml+xml", true, false)]
    [DataRow("image/svg+xml", true, false)]
    [DataRow("text/xml", true, false)]
    [DataRow("application/ld+json", false, true)]
    [DataRow("text/json", false, true)]
    public void Xml_and_json_groups_include_their_suffixes(string type, bool xml, bool json)
    {
        var parsed = MimeTypeRecord.Parse(type)!;

        MimeSniffing.IsXml(parsed).Should().Be(xml);
        MimeSniffing.IsJson(parsed).Should().Be(json);
    }
}
