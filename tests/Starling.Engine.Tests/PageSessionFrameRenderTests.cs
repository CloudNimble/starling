// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>A frame's document is laid out and painted inside the frame's box as part
/// of every page frame.</summary>
[TestClass]
public sealed class PageSessionFrameRenderTests
{
    private static readonly (byte, byte, byte, byte) Red = (255, 0, 0, 255);
    private static readonly (byte, byte, byte, byte) Blue = (0, 0, 255, 255);
    private static readonly (byte, byte, byte, byte) White = (255, 255, 255, 255);

    private const string Parent = """
        <style>body { margin: 0 } iframe { border: 0; display: block; width: 100px; height: 50px }</style>
        """;

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-iframe-element-2", "15.4.4")]
    public async Task A_frame_paints_its_document_inside_its_content_box()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnA("/child.html", """
            <style>body { margin: 0; background: blue } div { width: 10px; height: 10px; background: red }</style><div></div>
            """);
        var parent = origins.OnA("/parent.html", Parent + """<iframe src="/child.html"></iframe>""");
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 100), 16));
        (await session.NavigateAsync(parent)).IsOk.Should().BeTrue();

        using var frame = await session.RenderAsync();

        frame.GetPixel(5, 5).Should().Be(Red);
        frame.GetPixel(50, 25).Should().Be(Blue);
        frame.GetPixel(150, 25).Should().Be(White, "the frame ends at its content box");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-iframe-element-2", "15.4.4")]
    public async Task A_cross_origin_frame_paints_its_document()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnB("/child.html", "<style>body { margin: 0; background: blue }</style>");
        var parent = origins.OnA("/parent.html", Parent + $"""<iframe src="{origins.B}/child.html"></iframe>""");
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 100), 16));
        (await session.NavigateAsync(parent)).IsOk.Should().BeTrue();

        using var frame = await session.RenderAsync();

        frame.GetPixel(50, 25).Should().Be(Blue);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#update-the-rendering", "8.1.7.3")]
    public async Task A_frame_script_change_repaints_the_page_without_a_parent_change()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnA("/child.html", """
            <style>body { margin: 0; background: blue }</style>
            <script>parent.document.addEventListener('click', function () {
              setTimeout(function () { document.body.style.background = 'red'; parent.document.title = 'fired'; }, 500);
            });</script>
            """);
        var parent = origins.OnA("/parent.html", Parent + """<iframe src="/child.html"></iframe>""");
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 100), 16));
        (await session.NavigateAsync(parent)).IsOk.Should().BeTrue();
        using var before = await session.RenderAsync();
        await session.ClickAsync(150, 25);
        (await session.RenderAsync()).Dispose();

        var advanced = await session.AdvanceAsync(0);
        for (var time = 500; time <= 5000 && advanced.Title != "fired"; time += 500)
        {
            advanced = await session.AdvanceAsync(time);
        }

        advanced.Title.Should().Be("fired");
        var needsRender = await session.NeedsRenderAsync();
        using var after = await session.RenderAsync();

        before.GetPixel(50, 25).Should().Be(Blue);
        needsRender.Should().BeTrue("the frame's document changed");
        after.GetPixel(50, 25).Should().Be(Red);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-iframe-element-2", "15.4.4")]
    public async Task A_frame_lays_out_its_document_at_its_content_box_size()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnA("/child.html", """
            <style>body { margin: 0 } div { height: 50px; background: red }
            @media (min-width: 90px) { div { background: blue } }</style><div></div>
            """);
        var parent = origins.OnA("/parent.html", Parent + """<iframe src="/child.html" width="40"></iframe>""");
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 100), 16));
        (await session.NavigateAsync(parent)).IsOk.Should().BeTrue();

        using var frame = await session.RenderAsync();

        frame.GetPixel(95, 25).Should().Be(Blue, "the CSS width of 100px is the frame's viewport, not its width attribute");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-iframe-element-2", "15.4.4")]
    public async Task A_frame_paints_at_the_page_device_scale()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnA("/child.html", """
            <style>body { margin: 0; background: blue } div { width: 1px; height: 1px; background: red }</style><div></div>
            """);
        var parent = origins.OnA("/parent.html", Parent + """<iframe src="/child.html"></iframe>""");
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 100), 16) { DeviceScaleFactor = 2 });
        (await session.NavigateAsync(parent)).IsOk.Should().BeTrue();

        using var frame = await session.RenderAsync();

        frame.GetPixel(1, 1).Should().Be(Red);
        frame.GetPixel(2, 2).Should().Be(Blue);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/rendering.html#the-iframe-element-2", "15.4.4")]
    public async Task A_hidden_or_empty_frame_paints_nothing()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnA("/child.html", "<style>body { margin: 0; background: blue }</style>");
        var parent = origins.OnA("/parent.html", Parent + """
            <iframe src="/child.html" style="display: none"></iframe>
            <iframe src="/child.html" style="height: 0"></iframe>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 100), 16));
        (await session.NavigateAsync(parent)).IsOk.Should().BeTrue();

        using var frame = await session.RenderAsync();

        frame.GetPixel(50, 25).Should().Be(White);
    }
}
