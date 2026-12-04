// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

[TestClass]
public sealed class PageSessionFrameTests
{
    private static readonly (byte, byte, byte, byte) Red = (255, 0, 0, 255);
    private static readonly (byte, byte, byte, byte) Blue = (0, 0, 255, 255);

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-window-devicepixelratio", "4")]
    public async Task Device_scale_paints_device_pixels_and_reaches_devicePixelRatio()
    {
        using var files = new Pages();
        var url = files.Write("scale.html", """
            <style>html{background:#0000ff}body{margin:0}div{width:40px;height:30px;background:#ff0000}</style>
            <div></div>
            <script>
            document.title = String(window.devicePixelRatio);
            document.addEventListener('click', function(){ document.title = String(window.devicePixelRatio); });
            </script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(80, 60), 16));

        await session.SetDeviceScaleAsync(2);
        (await session.GetFrameSizeAsync()).Should().Be(new FramePixelSize(160, 120));
        var loaded = await session.NavigateAsync(url);

        loaded.Value.Title.Should().Be("2");
        loaded.Value.Viewport.Should().Be(new ViewportSize(80, 60));
        using var frame = await session.RenderAsync();
        frame.Width.Should().Be(160);
        frame.Height.Should().Be(120);
        frame.GetPixel(79, 59).Should().Be(Red);
        frame.GetPixel(81, 61).Should().Be(Blue);
        frame.GetPixel(159, 119).Should().Be(Blue);

        await session.SetDeviceScaleAsync(1.5);
        (await session.ClickAsync(10, 10)).Value.Title.Should().Be("1.5");
    }

    [TestMethod]
    [DataRow(81, 61, 1.25, 102, 77)]
    [DataRow(80, 60, 1.0, 80, 60)]
    [DataRow(33, 17, 3.0, 99, 51)]
    public async Task Frame_size_matches_the_rendered_frame_without_painting(
        int width, int height, double scale, int pixelWidth, int pixelHeight)
    {
        using var files = new Pages();
        var url = files.Write("plain.html", "<p>size</p>");
        await using var session = new PageSession(new RenderOptions(new ViewportSize(width, height), 16));
        await session.SetDeviceScaleAsync(scale);
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();

        var size = await session.GetFrameSizeAsync();
        using var frame = await session.RenderAsync();

        size.Should().Be(new FramePixelSize(pixelWidth, pixelHeight));
        frame.Width.Should().Be(pixelWidth);
        frame.Height.Should().Be(pixelHeight);
    }

    [TestMethod]
    [DataRow(0.0)]
    [DataRow(-1.0)]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(1e300)]
    [DataRow(1000.0)]
    public async Task Invalid_device_scale_is_rejected_and_keeps_the_frame_size(double scale)
    {
        await using var session = new PageSession(new RenderOptions(new ViewportSize(800, 600), 16));

        Func<Task> set = () => session.SetDeviceScaleAsync(scale);

        await set.Should().ThrowAsync<ArgumentOutOfRangeException>();
        (await session.GetFrameSizeAsync()).Should().Be(new FramePixelSize(800, 600));
    }

    [TestMethod]
    public async Task Static_page_stays_clean_across_advances_until_a_host_change()
    {
        using var files = new Pages();
        var url = files.Write("static.html", """
            <style>body{margin:0}div{height:400px;background:linear-gradient(#ff0000,#0000ff)}</style><div></div>
            """);
        var next = files.Write("next.html", "<p>next</p>");
        await using var session = new PageSession(new RenderOptions(new ViewportSize(80, 60), 16));
        (await session.NeedsRenderAsync()).Should().BeFalse();
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        (await session.NeedsRenderAsync()).Should().BeTrue();

        await RenderAsync(session);
        foreach (var time in new long[] { 100, 200, 300, 1_000 })
        {
            await session.AdvanceAsync(time);
            (await session.NeedsRenderAsync()).Should().BeFalse($"nothing changed by {time} ms");
        }

        await session.ScrollAsync(10, 10, 0, 50);
        (await session.NeedsRenderAsync()).Should().BeTrue();
        await RenderAsync(session);
        await session.ResizeAsync(new ViewportSize(90, 60));
        (await session.NeedsRenderAsync()).Should().BeTrue();
        await RenderAsync(session);
        await session.SetDeviceScaleAsync(2);
        (await session.NeedsRenderAsync()).Should().BeTrue();
        await RenderAsync(session);
        await session.AdvanceAsync(1_100);
        (await session.NeedsRenderAsync()).Should().BeFalse();
        (await session.NavigateAsync(next)).IsOk.Should().BeTrue();
        (await session.NeedsRenderAsync()).Should().BeTrue();
    }

    [TestMethod]
    public async Task Timer_change_marks_the_frame_dirty_only_when_it_runs()
    {
        using var files = new Pages();
        var url = files.Write("timer.html", """
            <p id=text>before</p>
            <script>document.addEventListener('click', function(){
              setTimeout(function(){ document.getElementById('text').textContent = 'after'; }, 100);
            });</script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(80, 60), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        (await session.ClickAsync("#text")).IsOk.Should().BeTrue();
        await RenderAsync(session);

        await session.AdvanceAsync(50);
        (await session.NeedsRenderAsync()).Should().BeFalse();
        await session.AdvanceAsync(150);
        (await session.NeedsRenderAsync()).Should().BeTrue();
    }

    [TestMethod]
    public async Task Hover_change_marks_the_frame_dirty_and_moving_within_the_target_does_not()
    {
        using var files = new Pages();
        var url = files.Write("hover.html", """
            <style>body{margin:0}div{width:40px;height:40px;background:#ff0000}div:hover{background:#0000ff}</style><div></div>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(80, 60), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await RenderAsync(session);

        await session.MoveAsync(10, 10);
        (await session.NeedsRenderAsync()).Should().BeTrue();
        using (var hovered = await session.RenderAsync())
        {
            hovered.GetPixel(10, 10).Should().Be(Blue);
        }
        await session.MoveAsync(20, 20);
        (await session.NeedsRenderAsync()).Should().BeFalse();
    }

    [TestMethod]
    public async Task Finite_animation_is_dirty_while_running_and_through_its_last_frame()
    {
        using var files = new Pages();
        var url = files.Write("animation.html", """
            <style>
            body{margin:0}
            @keyframes fade{from{background-color:rgb(255,0,0)}to{background-color:rgb(0,0,255)}}
            div{width:40px;height:40px;background:rgb(0,0,255)}
            .run{animation:fade 200ms linear}
            </style>
            <div></div>
            <script>document.addEventListener('click', function(){ document.querySelector('div').className = 'run'; });</script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(80, 60), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await session.ClickAsync(10, 10);
        await RenderAsync(session);

        await session.AdvanceAsync(100);
        (await session.NeedsRenderAsync()).Should().BeTrue();
        await RenderAsync(session);
        await session.AdvanceAsync(400);
        (await session.NeedsRenderAsync()).Should().BeTrue("the frame after the animation ends differs from the one mid-animation");
        using (var done = await session.RenderAsync())
        {
            done.GetPixel(10, 10).Should().Be(Blue);
        }
        await session.AdvanceAsync(500);
        (await session.NeedsRenderAsync()).Should().BeFalse();
    }

    [TestMethod]
    public async Task Typing_into_a_focused_input_marks_the_frame_dirty()
    {
        using var files = new Pages();
        var url = files.Write("input.html", "<input id=field style='font-size:20px'>");
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 60), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await session.FocusAsync("#field");
        await RenderAsync(session);

        await session.TypeTextAsync("Hi");

        (await session.NeedsRenderAsync()).Should().BeTrue();
    }

    private static async Task RenderAsync(PageSession session)
    {
        using var frame = await session.RenderAsync();
        (await session.NeedsRenderAsync()).Should().BeFalse("a render was just returned");
    }

    private sealed class Pages : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "starling-page-frames-" + Guid.NewGuid());

        public Pages() => System.IO.Directory.CreateDirectory(Directory);

        public string Write(string name, string html)
        {
            var path = Path.Combine(Directory, name);
            File.WriteAllText(path, "<!doctype html><html><body>" + html + "</body></html>");
            return new Uri(path).AbsoluteUri;
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
