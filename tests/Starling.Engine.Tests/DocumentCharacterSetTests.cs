// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#dom-document-characterset", "4.5")]
public sealed class DocumentCharacterSetTests
{
    private const string ReportScript =
        "<script>document.body.textContent = [document.characterSet, document.charset, document.inputEncoding].join('|');</script>";

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/parsing.html#determining-the-character-encoding", "13.2.3.2")]
    public async Task Transport_charset_label_names_the_document_encoding()
    {
        var text = await RenderOverHttpAsync(Encoding.ASCII.GetBytes("<!doctype html><body>" + ReportScript), "text/html; charset=latin1");

        text.Should().Be("windows-1252|windows-1252|windows-1252");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/parsing.html#prescan-a-byte-stream-to-determine-its-encoding", "13.2.3.2")]
    [DataRow("866", "IBM866")]
    [DataRow("iso_8859-2:1987", "ISO-8859-2")]
    [DataRow("koi8_r", "KOI8-R")]
    [DataRow("utf-16le", "UTF-8")]
    [DataRow("x-user-defined", "windows-1252")]
    [DataRow("iso-8859-10", "ISO-8859-10")]
    public async Task Meta_charset_label_names_the_document_encoding(string label, string expected)
    {
        var body = Encoding.ASCII.GetBytes($"<!doctype html><meta charset=\"{label}\"><body>" + ReportScript);

        var text = await RenderOverHttpAsync(body, "text/html");

        text.Should().Be($"{expected}|{expected}|{expected}");
    }

    [TestMethod]
    [Spec("encoding", "https://encoding.spec.whatwg.org/#replacement", "4.8")]
    public async Task Replacement_label_decodes_the_page_to_one_replacement_character()
    {
        var text = await RenderOverHttpAsync(Encoding.ASCII.GetBytes("<!doctype html><meta charset=iso-2022-kr><p>hidden</p>"), "text/html");

        text.Should().Be("�");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/parsing.html#determining-the-character-encoding", "13.2.3.2")]
    public async Task Transport_charset_outranks_meta_charset()
    {
        var body = Encoding.ASCII.GetBytes("<!doctype html><meta charset=koi8-r><body>" + ReportScript);

        var text = await RenderOverHttpAsync(body, "text/html; charset=windows-1251");

        text.Should().Be("windows-1251|windows-1251|windows-1251");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/parsing.html#determining-the-character-encoding", "13.2.3.2")]
    public async Task Byte_order_mark_outranks_transport_charset()
    {
        var body = Encoding.UTF8.GetPreamble().Concat(Encoding.ASCII.GetBytes("<!doctype html><body>" + ReportScript)).ToArray();

        var text = await RenderOverHttpAsync(body, "text/html; charset=windows-1252");

        text.Should().Be("UTF-8|UTF-8|UTF-8");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/parsing.html#determining-the-character-encoding", "13.2.3.2")]
    public async Task Local_file_uses_meta_charset_for_encoding_and_name()
    {
        var path = Path.Combine(Path.GetTempPath(), $"starling-charset-{Guid.NewGuid():N}.html");
        var png = Path.ChangeExtension(path, ".png");
        await File.WriteAllBytesAsync(path, Encoding.Latin1.GetBytes(
            "<!doctype html><meta charset=iso-8859-1><body><p id=p>café</p><script>document.getElementById('p').textContent += '|' + document.characterSet;</script>"));
        try
        {
            var result = await new StarlingEngine().RenderAsync(new Uri(path).AbsoluteUri, new RenderOptions(new ViewportSize(320, 180), 16f), png, CancellationToken.None);

            result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
            result.Value.DisplayText.Should().Be("café|windows-1252");
        }
        finally
        {
            File.Delete(path);
            File.Delete(png);
        }
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/parsing.html#determining-the-character-encoding", "13.2.3.2")]
    [DataRow("cp1251", "windows-1251")]
    [DataRow("iso-2022-kr", "replacement")]
    public async Task Iframe_document_reports_its_own_encoding(string label, string expected)
    {
        using var server = await StubHttpServer.StartAsync(request => request.Contains("GET /frame", StringComparison.Ordinal)
            ? Response(Encoding.ASCII.GetBytes($"<!doctype html><meta charset=\"{label}\"><p>frame</p>"), "text/html")
            : Response(Encoding.ASCII.GetBytes("""
                <!doctype html><meta charset="latin2"><body><p id="out">pending</p><script>
                window.addEventListener('load', function () {
                    var f = document.createElement('iframe');
                    f.onload = function () {
                        document.getElementById('out').textContent = document.characterSet + '|' + f.contentDocument.characterSet;
                    };
                    document.body.appendChild(f);
                    f.src = '/frame';
                });
                </script>
                """), "text/html"));

        var text = await RenderAsync($"http://127.0.0.1:{server.Port}/");

        text.Should().Be($"ISO-8859-2|{expected}");
    }

    private static async Task<string> RenderOverHttpAsync(byte[] body, string contentType)
    {
        using var server = await StubHttpServer.StartAsync(_ => Response(body, contentType));
        return await RenderAsync($"http://127.0.0.1:{server.Port}/");
    }

    private static async Task<string> RenderAsync(string url)
    {
        var png = Path.Combine(Path.GetTempPath(), $"starling-charset-{Guid.NewGuid():N}.png");
        try
        {
            var result = await new StarlingEngine().RenderAsync(url, new RenderOptions(new ViewportSize(320, 180), 16f), png, CancellationToken.None);

            result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
            return result.Value.DisplayText;
        }
        finally
        {
            File.Delete(png);
        }
    }

    private static byte[] Response(byte[] body, string contentType)
    {
        var head = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Connection: close\r\n\r\n");
        return [.. head, .. body];
    }
}
