// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>
/// A change to one shape of an inline <c>&lt;svg&gt;</c> paints the same
/// pixels as a page that had the changed state from the start.
/// </summary>
[TestClass]
[Spec("svg2", "https://www.w3.org/TR/SVG2/render.html")]
public sealed class InlineSvgRepaintTests
{
    private const string Grid = """
        <rect id="a" x="10" y="10" width="30" height="30"/>
        <rect id="b" x="35" y="20" width="30" height="30" fill-opacity="0.5"/>
        <circle id="c" cx="80" cy="80" r="15" stroke="#123" stroke-width="6"/>
        <rect id="d" x="60" y="5" width="30" height="20" stroke="#000" stroke-width="3" stroke-linejoin="miter"/>
        <path id="e" d="M5 95 L50 92 L5 89" fill="none" stroke="#06c" stroke-width="2" stroke-miterlimit="40"/>
        """;

    [SpecFact]
    [DataRow("#b{fill:#0a0}", "#b:hover{fill:#0a0}")]
    [DataRow("#b{transform:translate(20px,30px)}", "#b:hover{transform:translate(20px,30px)}")]
    [DataRow("#b{stroke:#f0f;stroke-width:12px}", "#b:hover{stroke:#f0f;stroke-width:12px}")]
    [DataRow("#b{display:none}", "#b:hover{opacity:0}")]
    [DataRow("#e{transform:translate(30px,0px)}", "#b:hover~#e{transform:translate(30px,0px)}")]
    public async Task A_hover_change_paints_as_the_changed_page_does(string changed, string hover)
    {
        using var files = new Pages();
        using var expected = await RenderAsync(files, "expected.html", changed);
        await using var session = await OpenAsync(files, "live.html", hover);
        using var before = await session.RenderAsync();
        await session.MoveAsync(50, 35);
        using var after = await session.RenderAsync();

        Differences(after, expected).Should().Be(0);
        Differences(before, expected).Should().BeGreaterThan(0);
    }

    [SpecFact]
    [Spec("css-animations-1", "https://www.w3.org/TR/css-animations-1/#animations", "3")]
    public async Task An_animated_shape_paints_each_frame_as_a_still_page_does()
    {
        using var files = new Pages();
        using var expected = await RenderAsync(files, "expected.html", "#c{transform:translate(-25px,-25px)}");
        await using var session = await OpenAsync(files, "live.html",
            "#c{animation:k 1s linear infinite}@keyframes k{from{transform:translate(0px,0px)}to{transform:translate(-50px,-50px)}}");
        await session.AdvanceAsync(0);
        using var first = await session.RenderAsync();
        await session.AdvanceAsync(500);
        using var half = await session.RenderAsync();

        Differences(half, expected).Should().Be(0);
        Differences(first, expected).Should().BeGreaterThan(0);
    }

    [SpecFact]
    [Spec("svg2", "https://www.w3.org/TR/SVG2/linking.html#URLReference", "16.1.6")]
    public async Task A_hover_with_a_change_to_another_svgs_gradient_paints_the_new_gradient()
    {
        using var files = new Pages();
        var url = files.Write("cross.html", """
            <style>body{margin:0;background:#fff}svg{display:block}#h:hover{fill:#00f}</style>
            <svg style="display:none"><linearGradient id="g"><stop id="s" offset="0" stop-color="#f00"/></linearGradient></svg>
            <svg width="100" height="100"><rect width="50" height="100" fill="url(#g)"/><rect id="h" x="50" width="50" height="100"/></svg>
            <script>document.addEventListener('click', function () { document.getElementById('s').style.stopColor = '#0f0'; });</script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(100, 100), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        using var before = await session.RenderAsync();
        await session.ClickAsync(75, 50);
        using var after = await session.RenderAsync();

        before.GetPixel(25, 50).Should().Be(((byte)255, (byte)0, (byte)0, (byte)255));
        after.GetPixel(25, 50).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        after.GetPixel(75, 50).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
    }

    [SpecFact]
    [Spec("css-animations-1", "https://www.w3.org/TR/css-animations-1/#animations", "3")]
    [DataRow("#c{transform:translate(-25px,-25px)}", "#c{animation:k 1s linear infinite}@keyframes k{from{transform:translate(0px,0px)}to{transform:translate(-50px,-50px)}}")]
    [DataRow("#b{fill:#0a0}", "#b{animation:k 1s steps(2,jump-none) infinite}@keyframes k{from{fill:#c33}to{fill:#0a0}}")]
    public async Task An_engine_frame_paints_an_animated_shape_as_a_still_page_does(string still, string animated)
    {
        using var files = new Pages();
        using var expected = await RenderAsync(files, "expected.html", still);
        var engine = new StarlingEngine();
        var url = files.Write("live.html", "<style>body{margin:0;background:#fff}svg{display:block}" + animated + "</style>"
            + "<svg width=\"100\" height=\"100\" fill=\"#c33\">" + Grid + "</svg>");
        var laid = await engine.LayoutPageAsync(url, new RenderOptions(new ViewportSize(100, 100), 16), CancellationToken.None);
        laid.IsOk.Should().BeTrue();
        using var page = laid.Value;

        using var first = engine.RenderFrame(page, 0);
        using var half = engine.RenderFrame(page, 500);

        Differences(half, expected).Should().Be(0);
        Differences(first, expected).Should().BeGreaterThan(0);
    }

    private static async Task<PageSession> OpenAsync(Pages files, string name, string css)
    {
        var url = files.Write(name, "<style>body{margin:0;background:#fff}svg{display:block}" + css + "</style>"
            + "<svg width=\"100\" height=\"100\" fill=\"#c33\">" + Grid + "</svg>");
        var session = new PageSession(new RenderOptions(new ViewportSize(100, 100), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        return session;
    }

    private static async Task<Starling.Common.Image.RenderedBitmap> RenderAsync(Pages files, string name, string css)
    {
        await using var session = await OpenAsync(files, name, css);
        return await session.RenderAsync();
    }

    private static int Differences(Starling.Common.Image.RenderedBitmap a, Starling.Common.Image.RenderedBitmap b)
    {
        var count = 0;
        for (var y = 0; y < 100; y++)
        {
            for (var x = 0; x < 100; x++)
            {
                if (a.GetPixel(x, y) != b.GetPixel(x, y))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private sealed class Pages : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "starling-svg-repaint-" + Guid.NewGuid());

        public Pages() => System.IO.Directory.CreateDirectory(Directory);

        public string Write(string name, string html)
        {
            var path = Path.Combine(Directory, name);
            File.WriteAllText(path, "<!doctype html><html><head></head><body>" + html + "</body></html>");
            return new Uri(path).AbsoluteUri;
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
