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
    [Spec("mimesniff", "https://mimesniff.spec.whatwg.org/#matching-an-audio-or-video-type-pattern", "6.2")]
    [DataRow("464F524D0000123441494646", "audio/aiff")]
    [DataRow("494433030000", "audio/mpeg")]
    [DataRow("4F67675300020000", "application/ogg")]
    [DataRow("4D546864000000060001", "audio/midi")]
    [DataRow("52494646FFFF000041564920", "video/avi")]
    [DataRow("524946462400000057415645", "audio/wave")]
    // An ftyp box of 20 bytes with major brand isom and compatible brand mp42.
    [DataRow("00000014667479706973736F000000006D703432", "video/mp4")]
    [DataRow("0000001466747970" + "6D703432000000006973736F", "video/mp4")]
    // An EBML header whose DocType (0x42 0x82), of length 4, is webm.
    [DataRow("1A45DFA3010000000000001F4286810142F78101428284776562684287", "application/octet-stream")]
    [DataRow("1A45DFA3010000000000001F4286810142F781014282847765626D4287", "video/webm")]
    // Two MPEG-1 Layer III frames at 128 kbit/s and 44.1 kHz: 417 bytes apart.
    [DataRow("MP3", "audio/mpeg")]
    public void An_untyped_audio_or_video_body_is_identified_from_its_bytes(string hex, string essence)
    {
        var body = hex == "MP3" ? Mp3Frames() : Convert.FromHexString(hex);
        MimeSniffing.ComputedType(null, noSniff: false, body).Essence.Should().Be(essence);
        MimeSniffing.ComputedType(null, noSniff: true, body).Essence.Should().Be(essence);
    }

    [SpecFact]
    [Spec("mimesniff", ComputedType, "7")]
    public void A_supported_media_label_takes_the_type_the_bytes_show()
    {
        MimeSniffing.ComputedType("audio/mpeg", noSniff: false, Mp3Frames()[..4]).Essence.Should().Be("audio/mpeg");
        MimeSniffing.ComputedType("video/webm", noSniff: false, Convert.FromHexString("00000014667479706973736F000000006D703432")).Essence.Should().Be("video/mp4");
        MimeSniffing.ComputedType("video/webm", noSniff: true, Convert.FromHexString("00000014667479706973736F000000006D703432")).Essence.Should().Be("video/webm");
        MimeSniffing.ComputedType("video/x-msvideo", noSniff: false, Convert.FromHexString("00000014667479706973736F000000006D703432")).Essence.Should().Be("video/x-msvideo");
    }

    private static byte[] Mp3Frames()
    {
        var body = new byte[421];
        byte[] header = [0xFF, 0xFB, 0x90, 0x00];
        header.CopyTo(body, 0);
        header.CopyTo(body, 417);
        return body;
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
