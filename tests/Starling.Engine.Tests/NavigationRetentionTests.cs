// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using System.Text;
using AwesomeAssertions;
using Starling.Bindings;
using Starling.Css.FontLoading;
using Starling.Dom;
using Starling.Paint;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>A session that navigates away from a document keeps nothing of it: the document, its elements,
/// windows, style, boxes and resources can be collected once the new document is shown.</summary>
[TestClass]
public sealed class NavigationRetentionTests
{
    private const string DestroyDocument = "https://html.spec.whatwg.org/multipage/document-lifecycle.html#destroying-documents";
    private const string UnloadDocument = "https://html.spec.whatwg.org/multipage/document-lifecycle.html#unloading-documents";
    private static readonly RenderOptions Options = new(new ViewportSize(320, 240), 16f);

    [TestMethod]
    [DataRow("/static.html", DisplayName = "static page")]
    [DataRow("/script.html", DisplayName = "script, timers and observers")]
    [DataRow("/frames.html", DisplayName = "frames")]
    [DataRow("/media.html", DisplayName = "images and web fonts")]
    [DataRow("/worker.html", DisplayName = "worker")]
    [DataRow("/network.html", DisplayName = "open fetch, WebSocket and EventSource")]
    [Spec("html", DestroyDocument, "7.6.4")]
    public async Task A_page_session_keeps_nothing_of_a_document_it_navigated_away_from(string path)
    {
        using var site = await Site.StartAsync();
        await using var session = new PageSession(Options);
        (await session.NavigateAsync(site.Url(path))).IsOk.Should().BeTrue();
        await StartAsync(session);
        await SettleAsync(session);
        var held = await TrackAsync(session);

        (await session.NavigateAsync(site.Url("/b.html"))).IsOk.Should().BeTrue();
        await SettleAsync(session, render: false);

        (await AliveAfterCollectionAsync(held)).Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("#link", DisplayName = "link click")]
    [DataRow("#location", DisplayName = "location.href")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsing-the-web.html#navigate", "7.4.2.2")]
    public async Task A_document_the_page_navigates_away_from_can_be_collected(string control)
    {
        using var site = await Site.StartAsync();
        await using var session = new PageSession(Options);
        (await session.NavigateAsync(site.Url("/script.html"))).IsOk.Should().BeTrue();
        await SettleAsync(session);
        var held = await TrackAsync(session);

        var clicked = await session.ClickAsync(control);

        clicked.Value.Url.Should().Be(site.Url("/b.html"));
        await SettleAsync(session);
        (await AliveAfterCollectionAsync(held)).Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsing-the-web.html#apply-the-history-step", "7.4.6.1")]
    public async Task Documents_left_by_back_and_forward_can_be_collected()
    {
        using var site = await Site.StartAsync();
        await using var session = new PageSession(Options);
        (await session.NavigateAsync(site.Url("/script.html"))).IsOk.Should().BeTrue();
        await SettleAsync(session);
        var first = await TrackAsync(session);
        (await session.NavigateAsync(site.Url("/frames.html"))).IsOk.Should().BeTrue();
        await SettleAsync(session);
        var second = await TrackAsync(session);

        (await session.BackAsync()).Value.Url.Should().Be(site.Url("/script.html"));
        await SettleAsync(session);
        var back = await TrackAsync(session);
        (await AliveAfterCollectionAsync([.. first, .. second])).Should().BeEmpty();

        (await session.ForwardAsync()).Value.Url.Should().Be(site.Url("/frames.html"));
        await SettleAsync(session);
        (await AliveAfterCollectionAsync(back)).Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsing-the-web.html#scroll-to-fragid", "7.4.2.3.3")]
    public async Task A_fragment_navigation_keeps_the_document()
    {
        using var site = await Site.StartAsync();
        await using var session = new PageSession(Options);
        (await session.NavigateAsync(site.Url("/script.html"))).IsOk.Should().BeTrue();
        await SettleAsync(session);
        var held = await TrackAsync(session);

        (await session.NavigateAsync(site.Url("/script.html#end"))).Value.Url.Should().Be(site.Url("/script.html#end"));
        await SettleAsync(session);

        (await IsShownAsync(session, held[0].Ref)).Should().BeTrue();
        (await session.QueryAsync("#out")).Single().Text.Should().Be("ticking");
    }

    [TestMethod]
    [DataRow("/static.html", DisplayName = "static page")]
    [DataRow("/script.html", DisplayName = "script, timers and observers")]
    [DataRow("/frames.html", DisplayName = "frames")]
    [DataRow("/media.html", DisplayName = "images and web fonts")]
    [DataRow("/network.html", DisplayName = "open fetch, WebSocket and EventSource")]
    [Spec("html", DestroyDocument, "7.6.4")]
    public async Task A_browser_session_keeps_nothing_of_a_page_it_navigated_away_from(string path)
    {
        using var site = await Site.StartAsync();
        using var session = new BrowserSession();
        var page = (await session.NavigateInteractiveAsync(site.Url(path), Options)).Value;
        page.Document.GetElementById("start")?.Click();
        await PumpAsync(page);
        var held = Track(page);

        var next = (await session.NavigateInteractiveAsync(site.Url("/b.html"), Options)).Value;
        page.Dispose();
        page = next;
        await PumpAsync(page);

        (await AliveAfterCollectionAsync(held)).Should().BeEmpty();
        page.Dispose();
    }

    [SpecFact]
    [Spec("html", UnloadDocument, "7.6.3")]
    public async Task A_browser_session_keeps_nothing_of_a_page_that_navigated_itself_away()
    {
        using var site = await Site.StartAsync();
        using var session = new BrowserSession();
        var page = (await session.NavigateInteractiveAsync(site.Url("/leave.html"), Options)).Value;
        var held = Track(page);
        await PumpAsync(page);

        var next = (await session.FollowPageNavigationsAsync(page, Options, CancellationToken.None))!.Value.Value;
        page.Dispose();
        page = next;
        await PumpAsync(page);

        page.Url.Should().Be(site.Url("/b.html"));
        (await AliveAfterCollectionAsync(held)).Should().BeEmpty();
        page.Dispose();
    }

    [SpecFact]
    [Spec("html", UnloadDocument, "7.6.3")]
    public async Task Navigating_away_aborts_the_documents_open_requests()
    {
        using var site = await Site.StartAsync();
        await using var session = new PageSession(Options);
        (await session.NavigateAsync(site.Url("/network.html"))).IsOk.Should().BeTrue();
        await StartAsync(session);
        await Task.WhenAll(site.Server.Requested("/held-fetch"), site.Server.Requested("/held-socket"), site.Server.Requested("/held-events"))
            .WaitAsync(TimeSpan.FromSeconds(10));

        (await session.NavigateAsync(site.Url("/b.html"))).IsOk.Should().BeTrue();

        await Task.WhenAll(site.Server.Aborted("/held-fetch"), site.Server.Aborted("/held-socket"), site.Server.Aborted("/held-events"))
            .WaitAsync(TimeSpan.FromSeconds(10));
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/workers.html#the-worker's-lifetime", "10.2.3")]
    public async Task Navigating_away_stops_the_documents_workers()
    {
        using var site = await Site.StartAsync();
        await using var session = new PageSession(Options);
        (await session.NavigateAsync(site.Url("/worker.html"))).IsOk.Should().BeTrue();
        await StartAsync(session);
        await SettleAsync(session);
        await site.Server.Requested("/tick").WaitAsync(TimeSpan.FromSeconds(10));

        (await session.NavigateAsync(site.Url("/b.html"))).IsOk.Should().BeTrue();
        await SettleAsync(session);
        var ticks = site.Server.Hits("/tick");
        await Task.Delay(300);
        await session.AdvanceAsync();

        site.Server.Hits("/tick").Should().Be(ticks);
    }

    // Pages whose work never settles start it after load, which would otherwise wait for it.
    private static async Task StartAsync(PageSession session)
    {
        if ((await session.QueryAsync("#start")).Count > 0)
        {
            (await session.ClickAsync("#start")).IsOk.Should().BeTrue();
        }
    }

    // Lets the page run its timers, frames and fetch completions for a while.
    private static async Task SettleAsync(PageSession session, bool render = true)
    {
        for (var i = 0; i < 5; i++)
        {
            await session.AdvanceAsync();
            await Task.Delay(20);
        }

        if (render)
        {
            await session.RenderAsync();
        }
    }

    private static async Task PumpAsync(LaidOutPage page)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 10; i++)
        {
            page.Scripting?.PumpFrame(clock.ElapsedMilliseconds);
            await Task.Delay(20);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<List<Held>> TrackAsync(PageSession session) => Track(await session.PageAsync());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<bool> IsShownAsync(PageSession session, WeakReference<object> document)
        => document.TryGetTarget(out var target) && ReferenceEquals(target, (await session.PageAsync()).Document);

    // The document first, then what the page and its frames own.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<Held> Track(LaidOutPage page)
    {
        var held = new List<Held>();
        void Add(string name, object? target)
        {
            if (target is not null)
            {
                held.Add(new Held(name, new WeakReference<object>(target)));
            }
        }

        Add("document", page.Document);
        Add("page", page);
        Add("box tree", page.Root);
        Add("style engine", page.Style);
        Add("layout session", page.LayoutSessionIfAny);
        Add("scroll state", page.ScrollState);
        Add("images", page.Images);
        Add("style sheets", page.Stylesheets);
        Add("web fonts", page.WebFonts);
        Add("font face set", page.Document.Fonts);
        Add("scripting", page.Scripting);
        Add("layout host", page.Scripting?.LayoutHost);
        foreach (var element in page.Document.DescendantElements())
        {
            Add("<" + element.LocalName + ">", element);
            if (element.LocalName == "iframe" && IFrameBinding.TryGetContext(element) is { } frame)
            {
                Add("frame context", frame);
                Add("frame document", frame.Document);
                Add("frame runtime", frame.Runtime);
                Add("frame window", frame.WindowObject);
            }
        }

        return held;
    }

    // The names of the tracked objects still alive once what the navigation left running has stopped.
    private static async Task<List<string>> AliveAfterCollectionAsync(List<Held> held)
    {
        var settle = System.Diagnostics.Stopwatch.StartNew();
        Collect();
        while (AnyAlive(held) && settle.ElapsedMilliseconds < 2_000)
        {
            await Task.Delay(20);
            Collect();
        }

        return held.Where(static h => h.Ref.TryGetTarget(out _)).Select(static h => h.Name).Distinct().ToList();
    }

    private static bool AnyAlive(List<Held> held) => held.Any(static h => h.Ref.TryGetTarget(out _));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Collect()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }

    private sealed record Held(string Name, WeakReference<object> Ref);

    private sealed class Site : IDisposable
    {
        private Site(ImageRouteServer server)
        {
            Server = server;
        }

        public ImageRouteServer Server { get; }

        public string Url(string path) => Server.Origin + path;

        public static async Task<Site> StartAsync()
        {
            var server = await ImageRouteServer.StartAsync();
            server.Page("/b.html", "<p>b</p>");
            server.Page("/static.html", "<h1>static</h1><p>text <b>bold</b></p><ul><li>one<li>two</ul>");
            server.Page("/script.html", """
                <p id=out>start</p>
                <a id=link href="/b.html">link</a>
                <button id=location onclick="location.href = '/b.html'">go</button>
                <div id=end style="margin-top: 400px">end</div>
                <script>
                const out = document.getElementById('out');
                setInterval(function () { out.dataset.n = String(Date.now()); }, 5);
                setTimeout(function later() { setTimeout(later, 50); }, 50);
                requestAnimationFrame(function frame() { requestAnimationFrame(frame); });
                new MutationObserver(function () {}).observe(document.body, { subtree: true, attributes: true });
                new ResizeObserver(function () {}).observe(out);
                new IntersectionObserver(function () {}).observe(out);
                document.addEventListener('click', function () {});
                window.addEventListener('message', function () {});
                window.keep = { doc: document, out: out };
                Promise.resolve().then(function () { out.textContent = 'ticking'; });
                </script>
                """);
            server.Page("/leave.html", """
                <p>leaving</p>
                <script>setTimeout(function () { location.href = '/b.html'; }, 20);</script>
                """);
            server.Page("/child.html", """
                <p>child</p>
                <script>
                setInterval(function () { document.title = String(Date.now()); }, 5);
                parent.addEventListener('message', function () {});
                </script>
                """);
            server.Page("/frames.html", """
                <iframe src="/child.html"></iframe>
                <iframe srcdoc="<p>srcdoc</p><script>setInterval(function () {}, 5)</script>"></iframe>
                <iframe></iframe>
                <script>
                frames[2].document.body.textContent = 'blank';
                frames[0].addEventListener('message', function () {});
                </script>
                """);
            server.Svg("/image.svg", 40, 30, "red");
            server.Svg("/background.svg", 20, 20, "blue");
            server.Raw("/font.ttf", static () => ImageRouteServer.Response(200, "font/ttf", FontBytes()));
            server.Page("/media.html", """
                <style>
                @font-face { font-family: Probe; src: url(/font.ttf); }
                p { font-family: Probe; }
                div { width: 40px; height: 40px; background-image: url(/background.svg); }
                </style>
                <p>web font text</p>
                <img src="/image.svg">
                <div></div>
                <script>
                const image = new Image();
                image.src = '/image.svg';
                document.fonts.load('16px Probe');
                </script>
                """);
            server.Raw("/worker.js", static () => ImageRouteServer.Response(200, "text/javascript", Encoding.UTF8.GetBytes("""
                setInterval(function () { fetch('/tick'); }, 20);
                onmessage = function (e) { postMessage(e.data); };
                """)));
            server.Raw("/tick", static () => ImageRouteServer.Response(200, "text/plain", "tick"u8.ToArray()));
            server.Page("/worker.html", """
                <button id=start>start</button>
                <script>
                start.onclick = function () {
                  const worker = new Worker('/worker.js');
                  worker.onmessage = function (e) { worker.postMessage(e.data); };
                  worker.postMessage('ping');
                };
                </script>
                """);
            server.Hold("/held-fetch");
            server.Hold("/held-socket");
            server.Hold("/held-events");
            server.Page("/network.html", """
                <button id=start>start</button>
                <script>
                start.onclick = function () {
                  fetch('/held-fetch').then(function (r) { return r.text(); });
                  const socket = new WebSocket('ws://' + location.host + '/held-socket');
                  socket.onmessage = function () {};
                  const events = new EventSource('/held-events');
                  events.onmessage = function () {};
                };
                </script>
                """);
            return new Site(server);
        }

        private static byte[] FontBytes()
        {
            var assembly = typeof(FontFaceRegistry).Assembly;
            var resource = assembly.GetManifestResourceNames()
                .First(static name => name.EndsWith("GeistMono-Variable.ttf", StringComparison.OrdinalIgnoreCase));
            using var stream = assembly.GetManifestResourceStream(resource)!;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }

        public void Dispose() => Server.Dispose();
    }
}
