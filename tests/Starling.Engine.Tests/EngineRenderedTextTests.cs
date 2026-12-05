// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>
/// <c>innerText</c> and <c>outerText</c> read the rendered text of an element from
/// its computed style. Each page writes the JSON of what it read into <c>#out</c>.
/// </summary>
[TestClass]
public sealed class EngineRenderedTextTests
{
    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#rendered-text-collection-steps", "rendered text collection steps")]
    public async Task innerText_collapses_white_space_and_breaks_lines_at_boxes()
    {
        var cases = await ReadAsync(
            "<div>  abc <span> def </span>\n ghi </div>",
            "<pre> a  b\nc</pre>",
            "<div>abc <br> def</div>",
            "<div>123<div>abc</div>def</div>",
            "<div><p>abc</p> <p>def</p></div>",
            "<div>abc <input> def</div>",
            "<div>abc <span style='display:inline-block'> def </span> ghi</div>",
            "<div style='white-space:pre-line'> a  \n  b </div>");

        cases.Should().Equal(
            "abc def ghi",
            " a  b\nc",
            "abc\ndef",
            "123\nabc\ndef",
            "abc\n\ndef",
            "abc  def",
            "abc def ghi",
            "a\nb");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#rendered-text-collection-steps", "rendered text collection steps")]
    public async Task innerText_skips_unrendered_and_hidden_content_and_applies_text_transform()
    {
        var cases = await ReadAsync(
            "<div>123<span style='display:none'>abc</span></div>",
            "<div>123<span style='visibility:hidden'>abc</span></div>",
            "<div style='display:none'> abc  def </div>",
            "<div><div style='text-transform:uppercase'>abc</div></div>",
            "<div>a<textarea>b</textarea>c</div>",
            "<div><details><summary>abc</summary>123</details></div>",
            "<div>abc<span style='float:left'>123</span>def</div>",
            "<div style='display:flex'><span>1</span><span>2</span></div>");

        cases.Should().Equal(
            "123",
            "123",
            " abc  def ",
            "ABC",
            "ac",
            "abc",
            "abc\n123\ndef",
            "1\n2");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#rendered-text-collection-steps", "rendered text collection steps")]
    public async Task innerText_separates_table_cells_with_tabs_and_rows_with_newlines()
    {
        var cases = await ReadAsync(
            "<div><table><tr><td>abc<td><td>def</table></div>",
            "<div><table><tr><td>abc<tr><td>def</table></div>",
            "<div>abc<table><td>def</table>ghi</div>");

        cases.Should().Equal("abc\t\tdef", "abc\ndef", "abc\ndef\nghi");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-outertext", "outerText")]
    public async Task outerText_getter_returns_the_same_text_as_innerText()
    {
        var html = """
            <!doctype html><html><body><p id="out">?</p>
            <div id="t">abc <b>def</b><div>ghi</div></div>
            <script>
                var t = document.getElementById('t');
                document.getElementById('out').textContent = JSON.stringify([t.innerText, t.outerText]);
            </script>
            </body></html>
            """;

        (await RunAsync(html)).Should().Be("""["abc def\nghi","abc def\nghi"]""");
    }

    // Each fragment becomes the first child of its own container; the result
    // lists the innerText of each fragment's root element in order.
    private static async Task<string[]> ReadAsync(params string[] fragments)
    {
        var containers = string.Concat(fragments.Select(f => "<section class='c'>" + f + "</section>"));
        var html = """
            <!doctype html><html><body><p id="out">?</p>
            """ + containers + """
            <script>
                var read = [];
                for (var c of document.querySelectorAll('section.c')) { read.push(c.firstElementChild.innerText); }
                document.getElementById('out').textContent = JSON.stringify(read);
            </script>
            </body></html>
            """;

        var json = await RunAsync(html);
        return System.Text.Json.JsonSerializer.Deserialize<string[]>(json)!;
    }

    private static async Task<string> RunAsync(string html)
    {
        var fixture = Path.Combine(Path.GetTempPath(), $"starling-innertext-{Guid.NewGuid():N}.html");
        try
        {
            await File.WriteAllTextAsync(fixture, html, CancellationToken.None);
            var engine = new StarlingEngine();
            var laid = await engine.LayoutPageAsync(
                new Uri(fixture).AbsoluteUri,
                new RenderOptions(new ViewportSize(800, 600), FontSize: 16f),
                CancellationToken.None);

            laid.IsOk.Should().BeTrue(laid.IsErr ? laid.Error.Message : "");
            using var page = laid.Value;
            return page.Document.GetElementById("out")!.TextContent;
        }
        finally
        {
            File.Delete(fixture);
        }
    }
}
