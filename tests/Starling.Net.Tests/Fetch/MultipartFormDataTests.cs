// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Net.Tests.Fetch;

[TestClass]
public sealed class MultipartFormDataTests
{
    private const string Fetch = "fetch";
    private const string BodyUrl = "https://fetch.spec.whatwg.org/#dom-body-formdata";
    private const string BodySection = "Body mixin: formData()";
    private const string Type = "multipart/form-data; boundary=B";

    private static WebFormData Parse(string body, string contentType = Type) =>
        MultipartFormData.Parse(Encoding.UTF8.GetBytes(body), contentType, 1234).Value;

    private static string? Error(string body, string contentType = Type)
    {
        var result = MultipartFormData.Parse(Encoding.UTF8.GetBytes(body), contentType, 0);
        return result.IsErr ? result.Error : null;
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public void Text_and_file_parts_become_entries_in_order()
    {
        var form = Parse(
            "--B\r\nContent-Disposition: form-data; name=\"a\"\r\n\r\nfirst\r\n"
            + "--B\r\ncontent-disposition: Form-Data; filename=\"f.txt\"; name=\"up\"\r\nContent-Type: image/png\r\n\r\né\0x\r\n"
            + "--B\r\nContent-Disposition: form-data; name=\"bare\"; filename=\"n\"\r\n\r\nz\r\n"
            + "--B\r\nContent-Disposition: form-data; name=\"a\"\r\n\r\n\r\n"
            + "--B--\r\n");

        form.Entries.Select(e => e.Name).Should().Equal("a", "up", "bare", "a");
        ((WebFormData.Entry.Text)form.Entries[0]).Value.Should().Be("first");
        var file = (WebFormData.Entry.Binary)form.Entries[1];
        var webFile = (WebFile)file.Value;
        (file.FileName, webFile.Name, webFile.Type, webFile.LastModified, webFile.Text()).Should().Be(("f.txt", "f.txt", "image/png", 1234L, "é\0x"));
        ((WebFormData.Entry.Binary)form.Entries[2]).Value.Type.Should().Be("text/plain");
        ((WebFormData.Entry.Text)form.Entries[3]).Value.Should().BeEmpty();
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public void Line_breaks_inside_a_value_belong_to_the_value()
    {
        var form = Parse(
            "--B\r\nContent-Disposition: form-data; name=\"a\"\r\n\r\n\r\nx\r\n\r\n-B\r\n\n\r\n"
            + "--B--");

        ((WebFormData.Entry.Text)form.Entries.Single()).Value.Should().Be("\r\nx\r\n\r\n-B\r\n\n");
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public void A_preamble_padding_and_epilogue_are_ignored()
    {
        var form = Parse(
            "preamble\r\n--B \t\r\nContent-Disposition: form-data; name=a\r\n\r\nv\r\n--B--\r\nepilogue --B\r\n");

        ((WebFormData.Entry.Text)form.Entries.Single()).Value.Should().Be("v");
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public void Quoted_boundaries_are_unescaped_and_names_reverse_the_html_escapes()
    {
        var form = Parse(
            "--a:b c\r\nContent-Disposition: form-data; name=\"q%22x;y%0D%0A\"; filename=\"C:\\dir\\%22.txt\"\r\n\r\nv\r\n--a:b c--",
            "multipart/form-data; charset=utf-8; boundary=\"a\\:b c\"");

        var file = (WebFormData.Entry.Binary)form.Entries.Single();
        (file.Name, file.FileName).Should().Be(("q\"x;y\r\n", "C:\\dir\\\".txt"));
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public void A_body_with_only_the_close_delimiter_has_no_entries()
    {
        Parse("--B--").Entries.Should().BeEmpty();
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    [DataRow("multipart/form-data")]
    [DataRow("multipart/form-data; boundary=")]
    [DataRow("multipart/form-data; boundary=\"B")]
    [DataRow("multipart/form-data; boundary=a<b")]
    [DataRow("multipart/form-data; boundary=12345678901234567890123456789012345678901234567890123456789012345678901")]
    [DataRow("text/plain; boundary=B")]
    public void A_missing_or_invalid_boundary_is_rejected(string contentType)
    {
        Error("--B--", contentType).Should().NotBeNull();
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    [DataRow("")]
    [DataRow("no boundary here")]
    [DataRow("--B\r\nContent-Disposition: form-data; name=\"a\"\r\n\r\nunterminated")]
    [DataRow("--B\r\nContent-Disposition: form-data; name=\"a\"\r\n")]
    [DataRow("--B\r\nContent-Disposition: form-data; name=\"a\"\r\n\r\nv\r\n--B")]
    [DataRow("--Bx\r\n\r\nv\r\n--B--")]
    [DataRow("--B\nContent-Disposition: form-data; name=\"a\"\n\nv\n--B--")]
    [DataRow("--B\r\n\r\nv\r\n--B--")]
    [DataRow("--B\r\nContent-Disposition: attachment; name=\"a\"\r\n\r\nv\r\n--B--")]
    [DataRow("--B\r\nContent-Disposition: form-data; filename=\"f\"\r\n\r\nv\r\n--B--")]
    [DataRow("--B\r\nContent-Disposition: form-data; name=\"a\r\n\r\nv\r\n--B--")]
    [DataRow("--B\r\nno colon\r\n\r\nv\r\n--B--")]
    public void A_malformed_body_is_rejected(string body)
    {
        Error(body).Should().NotBeNull();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#multipart-form-data", "multipart/form-data encoding algorithm")]
    public void Serialized_form_data_parses_back_to_the_same_entries()
    {
        var form = new WebFormData();
        form.Append("a\"\r\nb", "line\r\nbreak");
        form.Append("f", new WebBlob("xy"u8.ToArray(), "text/csv"), "q\".csv");

        var bytes = form.SerializeMultipart(out var contentType);
        var parsed = MultipartFormData.Parse(bytes, contentType, 0).Value;

        parsed.Entries.Select(e => e.Name).Should().Equal("a\"\r\nb", "f");
        ((WebFormData.Entry.Text)parsed.Entries[0]).Value.Should().Be("line\r\nbreak");
        var file = (WebFormData.Entry.Binary)parsed.Entries[1];
        (file.FileName, file.Value.Type, file.Value.Text()).Should().Be(("q\".csv", "text/csv", "xy"));
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public void Many_parts_parse_without_recursion()
    {
        var builder = new StringBuilder();
        for (var i = 0; i < 100000; i++)
        {
            builder.Append("--B\r\nContent-Disposition: form-data; name=\"n\"\r\n\r\nv\r\n");
        }

        builder.Append("--B--");

        Parse(builder.ToString()).Entries.Should().HaveCount(100000);
    }
}
