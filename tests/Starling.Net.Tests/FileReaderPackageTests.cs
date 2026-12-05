// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Net.Tests;

[TestClass]
public sealed class FileReaderPackageTests
{
    private const string Package = "https://w3c.github.io/FileAPI/#packaging-data";
    private const string PackageSection = "6.4 Packaging data";
    private const string MimeParse = "https://mimesniff.spec.whatwg.org/#parsing-a-mime-type";

    [SpecFact]
    [Spec("FileAPI", Package, PackageSection)]
    [DataRow(new byte[] { 0xEF, 0xBB, 0xBF, 0x41 }, null, "", "A")]
    [DataRow(new byte[] { 0xFF, 0xFE, 0x41, 0x00 }, "windows-1252", "", "A")]
    [DataRow(new byte[] { 0xFE, 0xFF, 0x00, 0x41 }, null, "text/plain;charset=utf-8", "A")]
    [DataRow(new byte[] { 0xE9 }, "windows-1252", "", "é")]
    [DataRow(new byte[] { 0xE9 }, " Latin1 ", "", "é")]
    [DataRow(new byte[] { 0xE9 }, null, "text/plain; charset=\"iso-8859-1\"", "é")]
    [DataRow(new byte[] { 0xE9 }, "no-such-label", "text/plain;charset=windows-1252", "é")]
    [DataRow(new byte[] { 0xE9 }, null, "text/plain;charset=bogus", "�")]
    [DataRow(new byte[] { 0x41, 0x42 }, "replacement", "", "�")]
    [DataRow(new byte[] { 0x41, 0x00 }, "utf-16le", "", "A")]
    public void ReadAsText_picks_the_BOM_then_the_label_then_the_type_charset_then_UTF8(byte[] bytes, string? label, string type, string expected)
    {
        var result = WebFileReader.Package(new WebBlob(bytes, type), new FileReadFormat.Text(label));

        result.Should().Be(new FileReaderResult.Text(expected));
    }

    [SpecFact]
    [Spec("FileAPI", Package, PackageSection)]
    public void DataURL_and_binary_string_encode_every_byte()
    {
        byte[] bytes = [0x00, 0x80, 0xFF];

        WebFileReader.Package(new WebBlob(bytes, "image/png"), new FileReadFormat.DataUrl())
            .Should().Be(new FileReaderResult.Text("data:image/png;base64,AID/"));
        WebFileReader.Package(new WebBlob(bytes, ""), new FileReadFormat.DataUrl())
            .Should().Be(new FileReaderResult.Text("data:application/octet-stream;base64,AID/"));
        WebFileReader.Package(new WebBlob(bytes, ""), new FileReadFormat.BinaryString())
            .Should().Be(new FileReaderResult.Text("\u0000\u0080ÿ"));
        ((FileReaderResult.Buffer)WebFileReader.Package(new WebBlob(bytes, ""), new FileReadFormat.ArrayBuffer())).Bytes.ToArray()
            .Should().Equal(bytes);
    }

    [SpecFact]
    [Spec("FileAPI", "https://w3c.github.io/FileAPI/#readOperation", "6.3 The read operation")]
    public void A_reader_runs_one_read_at_a_time_and_abort_drops_it()
    {
        var reader = new WebFileReader();
        var blob = new WebBlob(new byte[] { 0x61 }, "");

        var first = reader.Start(blob, new FileReadFormat.Text(null))!;
        reader.ReadyState.Should().Be(FileReaderState.Loading);
        reader.Start(blob, new FileReadFormat.Text(null)).Should().BeNull();

        reader.Abort().Should().BeSameAs(first);
        reader.IsCurrent(first).Should().BeFalse();
        reader.ReadyState.Should().Be(FileReaderState.Done);
        reader.Result.Should().BeNull();

        var second = reader.Start(blob, new FileReadFormat.Text(null))!;
        reader.Complete(second);
        reader.Result.Should().Be(new FileReaderResult.Text("a"));
        reader.Abort().Should().BeNull();
        reader.Result.Should().BeNull();
    }

    [SpecFact]
    [Spec("mimesniff", MimeParse, "4.4 Parsing a MIME type")]
    [DataRow("Text/HTML;Charset=\"utf-8\"", "text/html;charset=utf-8")]
    [DataRow(" text/plain ; a=1;a=2;b ; c=\"q\\\"uote\"", "text/plain;a=1;c=\"q\\\"uote\"")]
    [DataRow("text/plain;x=", "text/plain")]
    [DataRow("image/svg+xml", "image/svg+xml")]
    public void MIME_types_parse_and_serialize(string input, string serialized)
    {
        MimeTypeRecord.Parse(input)!.Serialize().Should().Be(serialized);
    }

    [SpecFact]
    [Spec("mimesniff", MimeParse, "4.4 Parsing a MIME type")]
    [DataRow("text")]
    [DataRow("/plain")]
    [DataRow("text/")]
    [DataRow("te xt/plain")]
    [DataRow("text/pläin")]
    public void Invalid_MIME_types_do_not_parse(string input)
    {
        MimeTypeRecord.Parse(input).Should().BeNull();
    }
}
