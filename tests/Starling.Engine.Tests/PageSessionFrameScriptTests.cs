// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>Frame documents run their scripts as windows of the live page: their own
/// timers, animation frames, events and microtask checkpoints.</summary>
[TestClass]
public sealed class PageSessionFrameScriptTests
{
    // The parent page's log: frames append to it through parent.note().
    private const string ParentLog = """
        <script>
        var notes = [];
        function note(value) { notes.push(value); document.title = notes.join(' '); }
        </script>
        """;

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/iframe-embed-object.html#iframe-load-event-steps", "4.8.5")]
    public async Task A_frame_document_runs_scripts_fires_its_events_then_the_frame_element_load()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnA("/child.html", """
            <script>
            parent.note('script');
            document.addEventListener('DOMContentLoaded', function () { parent.note('dcl'); });
            addEventListener('load', function () { parent.note('load'); });
            setTimeout(function () { parent.note('timeout'); }, 5000);
            requestAnimationFrame(function () { parent.note('frame'); });
            </script>
            """);
        var parent = origins.OnA("/parent.html", ParentLog + """
            <iframe src="/child.html" onload="note('iframe-load')"></iframe>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 200), 16));

        var loaded = await session.NavigateAsync(parent);
        var advanced = await AdvanceTo(session, 0, 6000);

        loaded.Value.Title.Should().Be("script dcl load iframe-load frame");
        advanced.Title.Should().Be("script dcl load iframe-load frame timeout");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#perform-a-microtask-checkpoint", "8.1.7.3")]
    public async Task A_promise_job_of_a_frame_realm_runs_at_the_checkpoint_of_the_parent_script()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnA("/child.html", "<p>child</p>");
        var parent = origins.OnA("/parent.html", ParentLog + """
            <iframe src="/child.html"></iframe>
            <script>
            addEventListener('load', function () {
              var w = frames[0];
              w.Promise.resolve().then(function () { note('frame-job'); });
              setTimeout(function () { note('task'); }, 0);
              note('sync');
            });
            </script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 200), 16));

        var loaded = await session.NavigateAsync(parent);

        loaded.Value.Title.Should().Be("sync frame-job task");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/document-lifecycle.html#destroy-a-child-navigable", "7.3.4")]
    public async Task Removing_a_frame_stops_its_timers_and_animation_frames()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnA("/child.html", """
            <script>
            setTimeout(function () {
              setInterval(function () { parent.note('tick'); }, 1000);
              (function loop() { requestAnimationFrame(function () { parent.document.body.setAttribute('data-frames', ++parent.frameCount); loop(); }); })();
            }, 3000);
            </script>
            """);
        var parent = origins.OnA("/parent.html", ParentLog + """
            <button onclick="document.querySelector('iframe').remove()">remove</button>
            <iframe src="/child.html"></iframe>
            <script>var frameCount = 0;</script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 200), 16));
        (await session.NavigateAsync(parent)).IsOk.Should().BeTrue();

        var ticking = await AdvanceTo(session, 0, 8000);
        var framesBeforeRemoval = await FrameCount(session);
        await session.ClickAsync("button");
        var removed = await AdvanceTo(session, 8000, 16000);

        ticking.Title.Should().StartWith("tick tick");
        removed.Title.Should().Be(ticking.Title, "the removed frame's interval no longer runs");
        framesBeforeRemoval.Should().BeGreaterThan(0);
        (await FrameCount(session)).Should().Be(framesBeforeRemoval, "the removed frame's animation frames no longer run");
    }

    private static async Task<int> FrameCount(PageSession session)
    {
        return int.Parse((await session.QueryAsync("body"))[0].Html.Split("data-frames=\"")[1].Split('"')[0], System.Globalization.CultureInfo.InvariantCulture);
    }

    // The live clock moves at most one second per advance, so step through the interval.
    private static async Task<PageState> AdvanceTo(PageSession session, long from, long to)
    {
        var state = await session.AdvanceAsync(from);
        for (var time = from + 500; time <= to; time += 500)
        {
            state = await session.AdvanceAsync(time);
        }

        return state;
    }
}
