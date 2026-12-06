// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Frames that script removes from the page: nothing the page keeps holds
/// their elements, documents or windows.</summary>
[TestClass]
public sealed class FrameRemovalTests
{
    // More frames than a page may hold windows for, so some loads wait for a slot.
    private const int Frames = 150;

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/document-sequences.html#destroy-a-child-navigable", "7.3.1.4")]
    public async Task Removed_frames_and_their_documents_and_windows_can_be_collected()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(
                "<!doctype html><p>child</p><script>setInterval(function () { document.title = String(Date.now()); }, 5);"
                + "new MutationObserver(function () {}).observe(document.body, { childList: true });"
                + "addEventListener('message', function () {}); fetch(location.href);</script>");
            ctx.Response.ContentType = "text/html";
            ctx.Response.OutputStream.Write(bytes);
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run($$"""
            var loaded = 0;
            for (let i = 0; i < {{Frames}}; i++) {
              const f = document.createElement('iframe');
              f.name = 'f' + i;
              f.onload = function () { if (++loaded == 50) { log('loaded'); } };
              document.body.appendChild(f);
              f.src = i % 2 ? '{{server.BaseUrl}}/child.html?' + i : 'about:blank';
              f.contentWindow.addEventListener('message', function () {});
            }
            """);
        await page.PumpUntilLogged(1);
        var held = Track(page);

        page.Run("document.querySelectorAll('iframe').forEach(function (f) { f.remove(); }); log('removed');");
        await page.PumpFor(100);
        Collect();

        held.Count(static w => w.TryGetTarget(out _)).Should().Be(0);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference<object>> Track(LoopbackPage page)
    {
        var held = new List<WeakReference<object>>();
        foreach (var frame in page.Document.GetElementsByTagName("iframe"))
        {
            held.Add(new WeakReference<object>(frame));
            if (IFrameBinding.TryGetContext(frame) is { } context)
            {
                held.Add(new WeakReference<object>(context));
                held.Add(new WeakReference<object>(context.Document));
                if (context.Runtime is { } runtime)
                {
                    held.Add(new WeakReference<object>(runtime.Realm));
                }
            }
        }

        held.Count.Should().BeGreaterThan(Frames * 2);
        return held;
    }

    private static void Collect()
    {
        for (var i = 0; i < 4; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
