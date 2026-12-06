// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Starling.Bindings;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>Frames that script removes from a page the session keeps showing: nothing the
/// session, page or layout keeps holds their elements, documents or windows.</summary>
[TestClass]
public sealed class FrameRemovalTests
{
    // More frames than a page may hold windows for, so some loads wait for a slot.
    private const int Frames = 150;

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/document-sequences.html#destroy-a-child-navigable", "7.3.1.4")]
    public async Task Removed_frames_of_a_live_page_and_their_documents_and_windows_can_be_collected()
    {
        using var origins = await FrameOrigins.StartAsync();
        origins.OnA("/child.html", """
            <p>child</p>
            <script>
            setInterval(function () { document.title = String(Date.now()); }, 5);
            new MutationObserver(function () {}).observe(document.body, { childList: true });
            addEventListener('message', function () {});
            fetch(location.href);
            </script>
            """);
        var url = origins.OnA("/parent.html", $$"""
            <title>parent</title><body>
            <script>
            for (let i = 0; i < {{Frames}}; i++) {
              const f = document.createElement('iframe');
              f.name = 'f' + i;
              document.body.appendChild(f);
              f.src = i % 2 ? '/child.html?' + i : 'about:blank';
              f.contentWindow.addEventListener('message', function () {});
            }
            const poll = setInterval(function () {
              if (!document.documentElement.hasAttribute('data-remove')) { return; }
              clearInterval(poll);
              document.querySelectorAll('iframe').forEach(function (f) { f.remove(); });
              document.body.offsetHeight;
              document.title = 'removed';
            }, 10);
            </script>
            """);
        using var session = new BrowserSession();
        var options = new RenderOptions(new ViewportSize(320, 240), 16f);
        var page = (await session.NavigateInteractiveAsync(url, options)).Value;
        var held = Track(page);

        page.Document.DocumentElement!.SetAttribute("data-remove", "");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (TitleOf(page) != "removed" && clock.ElapsedMilliseconds < 10_000)
        {
            page.Scripting!.PumpFrame(clock.ElapsedMilliseconds, page.Viewport.Height);
            await Task.Delay(10);
        }

        TitleOf(page).Should().Be("removed");
        var shown = session.RelayoutCurrent(page, options);
        page.Dispose();
        page = shown;
        for (var i = 0; i < 10; i++)
        {
            page.Scripting!.PumpFrame(clock.ElapsedMilliseconds, page.Viewport.Height);
            await Task.Delay(10);
        }

        Collect();

        page.Document.GetElementsByTagName("iframe").Should().BeEmpty();
        held.Where(static w => w.TryGetTarget(out _)).Should().BeEmpty();
        page.Dispose();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference<object>> Track(LaidOutPage page)
    {
        var held = new List<WeakReference<object>>();
        foreach (var frame in page.Document.GetElementsByTagName("iframe"))
        {
            held.Add(new WeakReference<object>(frame));
            if (IFrameBinding.TryGetContext(frame) is { } context)
            {
                held.Add(new WeakReference<object>(context));
                held.Add(new WeakReference<object>(context.Document));
            }
        }

        held.Count.Should().BeGreaterThan(Frames * 2);
        return held;
    }

    private static string? TitleOf(LaidOutPage page)
        => page.Document.GetElementsByTagName("title").FirstOrDefault()?.TextContent;

    private static void Collect()
    {
        for (var i = 0; i < 4; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
