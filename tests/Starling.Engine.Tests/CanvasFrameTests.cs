// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>A script-drawn canvas bitmap is the canvas element's replaced
/// content in a rendered frame.</summary>
[TestClass]
public sealed class CanvasFrameTests
{
    private const string Canvas = "https://html.spec.whatwg.org/multipage/canvas.html#the-canvas-element";

    private static string Pixel(RenderedBitmap frame, int x, int y)
    {
        var i = (y * frame.Width + x) * 4;
        return $"{frame.Rgba[i]},{frame.Rgba[i + 1]},{frame.Rgba[i + 2]},{frame.Rgba[i + 3]}";
    }

    [SpecFact]
    [Spec("html", Canvas, "4.12.5")]
    public async Task Script_drawn_fill_appears_in_the_frame_and_redraws_invalidate_it()
    {
        using var files = new Pages();
        var url = files.Write("canvas.html", """
            <style>body{margin:0;background:rgb(255,255,255)}canvas{display:block}</style>
            <canvas id=c width=40 height=30></canvas>
            <script>
              var ctx = document.getElementById('c').getContext('2d');
              ctx.fillStyle = 'rgb(255,0,0)';
              ctx.fillRect(10, 5, 20, 10);
              document.addEventListener('click', function(){
                setTimeout(function(){ ctx.fillStyle = 'rgb(0,0,255)'; ctx.fillRect(10, 5, 20, 10); }, 100);
              });
            </script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(80, 60), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();

        using (var frame = await session.RenderAsync())
        {
            Pixel(frame, 15, 10).Should().Be("255,0,0,255");
            Pixel(frame, 5, 10).Should().Be("255,255,255,255", "the bitmap is transparent outside the fill");
            Pixel(frame, 60, 10).Should().Be("255,255,255,255", "the canvas is 40px wide");
        }

        await session.ClickAsync(15, 10);
        await session.AdvanceAsync(150);

        (await session.NeedsRenderAsync()).Should().BeTrue("the bitmap changed without a layout change");
        using var redrawn = await session.RenderAsync();
        Pixel(redrawn, 15, 10).Should().Be("0,0,255,255");
    }

    private sealed class Pages : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "starling-canvas-frames-" + Guid.NewGuid());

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
