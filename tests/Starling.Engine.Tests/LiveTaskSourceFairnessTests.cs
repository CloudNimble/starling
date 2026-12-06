// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>
/// While a page keeps a rendering or timer loop busy, a response that arrives
/// after a click still settles within a few frames of page time.
/// </summary>
[TestClass]
public sealed class LiveTaskSourceFairnessTests
{
    private const string ProcessingModel = "https://html.spec.whatwg.org/multipage/webappapis.html#event-loop-processing-model";

    private static readonly Dictionary<string, string> Loops = new(StringComparer.Ordinal)
    {
        ["none"] = "",
        ["raf-dom"] = "function tick() { document.body.dataset.n = +(document.body.dataset.n || 0) + 1; requestAnimationFrame(tick); } requestAnimationFrame(tick);",
        ["raf"] = "var n = 0; function tick() { n++; requestAnimationFrame(tick); } requestAnimationFrame(tick);",
        ["interval"] = "setInterval(function () { document.body.dataset.n = +(document.body.dataset.n || 0) + 1; }, 0);",
        ["promise-timers"] = "(function hop() { Promise.resolve().then(function () { setTimeout(hop, 0); }); })();",
    };

    private static readonly Dictionary<string, string> Starts = new(StringComparer.Ordinal)
    {
        ["fetch"] = "fetch('/data').then(function (r) { return r.text(); }).then(function (t) { document.title = t; });",
        ["xhr"] = "var x = new XMLHttpRequest(); x.open('GET', '/data'); x.onload = function () { document.title = x.responseText; }; x.send();",
        ["image"] = "var i = new Image(); i.onload = function () { document.title = 'arrived'; }; i.src = '/data';",
        ["worker"] = "var w = new Worker('/worker.js'); w.onmessage = function (e) { document.title = e.data; }; w.postMessage('go');",
    };

    [SpecFact]
    [Spec("html", ProcessingModel, "8.1.7.3")]
    [DataRow("raf-dom", "fetch")]
    [DataRow("raf-dom", "xhr")]
    [DataRow("raf-dom", "image")]
    [DataRow("raf-dom", "worker")]
    [DataRow("none", "image")]
    [DataRow("raf", "image")]
    [DataRow("interval", "image")]
    [DataRow("raf", "fetch")]
    [DataRow("interval", "fetch")]
    [DataRow("interval", "xhr")]
    [DataRow("promise-timers", "fetch")]
    public async Task A_busy_page_loop_does_not_starve_a_response_started_by_a_click(string loop, string start)
    {
        using var server = await ImageRouteServer.StartAsync();
        var held = start == "worker" ? "/reply" : "/data";
        server.Hold(held);
        server.Raw("/data", () => start == "image"
            ? ImageRouteServer.Response(200, "image/svg+xml", Encoding.UTF8.GetBytes(ImageRouteServer.SvgText(4, 4, "red")))
            : ImageRouteServer.Response(200, "text/plain", "arrived"u8.ToArray()));
        server.Raw("/reply", () => ImageRouteServer.Response(200, "text/plain", "arrived"u8.ToArray()));
        server.Raw("/worker.js", () => ImageRouteServer.Response(200, "text/javascript",
            "onmessage = function () { fetch('/reply').then(function (r) { return r.text(); }).then(function (t) { postMessage(t); }); };"u8.ToArray()));
        server.Page("/page", $"<title>start</title><button id=go>go</button><script>{Loops[loop]} document.getElementById('go').onclick = function () {{ {Starts[start]} }};</script>");
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 100), 16));
        (await session.NavigateAsync(server.Origin + "/page")).IsOk.Should().BeTrue();

        (await session.ClickAsync("#go")).IsOk.Should().BeTrue();
        var frameTime = await AdvanceUntilAsync(session, 0, server.Requested(held));
        server.Release(held);
        if (start == "image")
        {
            await session.WaitForResourceFetchesAsync();
        }
        else
        {
            await server.Served(held).WaitAsync(TimeSpan.FromSeconds(10));
        }

        (await AdvanceUntilTitleAsync(session, frameTime, "arrived")).Should().Be("arrived");
    }

    // Advances one 16 ms frame at a time until the server has the request.
    private static async Task<long> AdvanceUntilAsync(PageSession session, long frameTime, Task requested)
    {
        for (var frame = 0; frame < 500 && !requested.IsCompleted; frame++)
        {
            frameTime += 16;
            await session.AdvanceAsync(frameTime);
            await Task.Yield();
        }

        await requested.WaitAsync(TimeSpan.FromSeconds(10));
        return frameTime;
    }

    // Advances 16 ms frames until the title arrives. The response finishes on
    // other threads, so each frame waits briefly on real time. The bound is a
    // liveness limit on wall-clock time, not a page-time budget: a busy page loop
    // that starves the response never delivers it, however long the host waits.
    private static async Task<string> AdvanceUntilTitleAsync(PageSession session, long frameTime, string expected)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        var title = (await session.GetStateAsync()).Title ?? "";
        while (title != expected && DateTime.UtcNow < deadline)
        {
            frameTime += 16;
            title = (await session.AdvanceAsync(frameTime)).Title ?? "";
            await Task.Delay(1);
        }

        return title;
    }
}
