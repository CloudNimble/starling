// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Starling.Js.Hosting.Workers;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// Dedicated workers: <c>new Worker()</c>, messaging in both directions, the
/// worker global scope, error reporting and termination. Each worker runs on
/// its own thread, so every test pumps the page until a bounded condition holds.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class WorkerTests
{
    private const string PageUrl = "https://example.test/app/index.html";
    private const string WorkersUrl = "https://html.spec.whatwg.org/multipage/workers.html#dedicated-workers-and-the-worker-interface";
    private const string WorkersSection = "10.2.6.3 Dedicated workers and the Worker interface";
    private const string ScopeUrl = "https://html.spec.whatwg.org/multipage/workers.html#the-workerglobalscope-common-interface";
    private const string ScopeSection = "10.2.1.1 The WorkerGlobalScope common interface";
    private const string DedicatedScopeUrl = "https://html.spec.whatwg.org/multipage/workers.html#dedicated-workers-and-the-dedicatedworkerglobalscope-interface";
    private const string DedicatedScopeSection = "10.2.1.2 Dedicated workers and the DedicatedWorkerGlobalScope interface";
    private const string RunUrl = "https://html.spec.whatwg.org/multipage/workers.html#run-a-worker";
    private const string RunSection = "10.2.4 Processing model";
    private const string ErrorsUrl = "https://html.spec.whatwg.org/multipage/workers.html#runtime-script-errors-2";
    private const string ErrorsSection = "10.2.5 Runtime script errors";
    private const string ImportUrl = "https://html.spec.whatwg.org/multipage/workers.html#importing-scripts-and-libraries";
    private const string ImportSection = "10.3.1 Importing scripts and libraries";
    private const string TransferUrl = "https://html.spec.whatwg.org/multipage/structured-data.html#structuredserializewithtransfer";
    private const string TransferSection = "2.7.6 StructuredSerializeWithTransfer";

    private static string DataWorker(string source) =>
        "'data:text/javascript;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(source)) + "'";

    [SpecFact]
    [Spec("html", WorkersUrl, WorkersSection)]
    public async Task Messages_round_trip_between_page_and_worker()
    {
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{DataWorker("onmessage = function (e) { postMessage({ echo: e.data.n * 2, list: e.data.list }); };")}});
            worker.onmessage = function (e) {
                log(['reply', e.data.echo, e.data.list.join(','), e instanceof MessageEvent, e.target === worker].join('|'));
            };
            worker.postMessage({ n: 21, list: [1, 2] });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("reply|42|1,2|true|true");
    }

    [SpecFact]
    [Spec("html", TransferUrl, TransferSection)]
    public async Task Transferred_buffers_are_detached_in_the_sender()
    {
        var worker = DataWorker("onmessage = function (e) { var b = e.data; new Uint8Array(b)[0] = 9; postMessage(b, [b]); postMessage('after:' + b.byteLength); };");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            var buffer = new Uint8Array([1, 2, 3]).buffer;
            worker.onmessage = function (e) {
                log(typeof e.data === 'string' ? e.data : 'back:' + e.data.byteLength + ':' + new Uint8Array(e.data)[0]);
            };
            worker.postMessage(buffer, { transfer: [buffer] });
            log('sent:' + buffer.byteLength);
            """);

        await page.PumpUntilLogged(3);

        page.Log.Should().Equal("sent:0", "back:3:9", "after:0");
    }

    [SpecFact]
    [Spec("html", TransferUrl, TransferSection)]
    public async Task Transfer_list_errors_throw_before_anything_is_sent()
    {
        var worker = DataWorker("onmessage = function (e) { postMessage('got:' + e.data); };");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onmessage = function (e) { log(e.data); };
            var buffer = new ArrayBuffer(4);
            function name(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            log([name(function () { worker.postMessage(1, [buffer, buffer]); }),
                 name(function () { worker.postMessage(new SharedArrayBuffer(4)); }),
                 name(function () { worker.postMessage(function () {}); }),
                 name(function () { worker.postMessage(1, [1]); }),
                 name(function () { worker.postMessage(); }),
                 buffer.byteLength].join('|'));
            worker.postMessage('ok');
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("DataCloneError|DataCloneError|DataCloneError|TypeError|TypeError|4", "got:ok");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#message-ports", "9.4.3 Message ports")]
    public async Task A_transferred_port_connects_the_page_and_the_worker()
    {
        var worker = DataWorker("onmessage = function (e) { var port = e.ports[0]; port.onmessage = function (m) { port.postMessage('pong:' + m.data); }; port.postMessage('ready'); };");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            var channel = new MessageChannel();
            channel.port1.onmessage = function (e) {
                log(e.data);
                if (e.data === 'ready') { channel.port1.postMessage('ping'); }
            };
            worker.postMessage('port', [channel.port2]);
            var again = 'none';
            try { worker.postMessage('again', [channel.port2]); } catch (e) { again = e.name; }
            log(again);
            """);

        await page.PumpUntilLogged(3);

        page.Log.Should().Equal("DataCloneError", "ready", "pong:ping");
    }

    [SpecFact]
    [Spec("html", WorkersUrl, WorkersSection)]
    public async Task Terminate_stops_a_worker_stuck_in_a_loop()
    {
        var before = WorkerThread.RunningCount;
        var worker = DataWorker("postMessage('looping'); while (true) {}");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onmessage = function (e) { log(e.data); worker.terminate(); worker.postMessage('ignored'); log('terminated'); };
            """);

        await page.PumpUntilLogged(2);
        await page.PumpUntil(() => WorkerThread.RunningCount == before);

        page.Log.Should().Equal("looping", "terminated");
    }

    [SpecFact]
    [Spec("html", RunUrl, RunSection)]
    public async Task Disposing_the_session_stops_every_worker_thread()
    {
        var before = WorkerThread.RunningCount;
        var busy = DataWorker("postMessage('busy'); while (true) {}");
        var idle = DataWorker("postMessage('idle');");
        var timers = DataWorker("setInterval(function () {}, 1); postMessage('timers');");
        var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            [new Worker({{busy}}), new Worker({{idle}}), new Worker({{timers}})].forEach(function (w) {
                w.onmessage = function (e) { log(e.data); };
            });
            """);
        await page.PumpUntilLogged(3);
        var running = WorkerThread.RunningCount;

        page.Dispose();

        running.Should().Be(before + 3);
        WorkerThread.RunningCount.Should().Be(before);
        page.Log.Should().BeEquivalentTo("busy", "idle", "timers");
    }

    [SpecFact]
    [Spec("html", DedicatedScopeUrl, DedicatedScopeSection)]
    public async Task Close_discards_queued_tasks_and_ends_the_worker()
    {
        var before = WorkerThread.RunningCount;
        var worker = DataWorker("""
            onmessage = function (e) {
                postMessage('got:' + e.data);
                if (e.data === 1) {
                    close();
                    postMessage('after close');
                    setTimeout(function () { postMessage('timer'); }, 0);
                }
            };
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onmessage = function (e) { log(e.data); };
            worker.postMessage(1);
            worker.postMessage(2);
            """);

        await page.PumpUntil(() => WorkerThread.RunningCount == before && page.Log.Length >= 2);
        await page.PumpFor(50);

        page.Log.Should().Equal("got:1", "after close");
    }

    [SpecFact]
    [Spec("fileapi", "https://w3c.github.io/FileAPI/#lifeTime", "8.3.3 Lifetime of blob URLs")]
    public async Task A_blob_worker_starts_even_when_its_url_is_revoked_at_once()
    {
        using var page = new LoopbackPage(PageUrl);
        page.Run("""
            var url = URL.createObjectURL(new Blob(["postMessage('blob:' + location.protocol + ':' + location.origin);"], { type: 'text/javascript' }));
            var worker = new Worker(url);
            URL.revokeObjectURL(url);
            worker.onmessage = function (e) { log(e.data); };
            var late = new Worker(url);
            late.onerror = function (e) { log('revoked:' + e.type); };
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().BeEquivalentTo("blob:blob::https://example.test", "revoked:error");
    }

    [SpecFact]
    [Spec("html", ImportUrl, ImportSection)]
    public async Task Blob_urls_work_for_importScripts_and_module_imports()
    {
        var classic = DataWorker("""
            onmessage = function (e) {
                importScripts(e.data);
                var own = URL.createObjectURL(new Blob(["fromWorker = 'worker';"], { type: 'text/javascript' }));
                importScripts(own);
                var plain = URL.createObjectURL(new Blob(['x = 1;'], { type: 'text/plain' }));
                var failure;
                try { importScripts(plain); } catch (err) { failure = err.name; }
                postMessage([fromPage, fromWorker, failure].join('|'));
            };
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var library = URL.createObjectURL(new Blob(["fromPage = 'page';"], { type: 'text/javascript' }));
            var dependency = URL.createObjectURL(new Blob(['export const value = 7;'], { type: 'text/javascript' }));
            var module = URL.createObjectURL(new Blob(["import { value } from '" + dependency + "'; postMessage('module:' + value);"], { type: 'text/javascript' }));
            var classic = new Worker({{classic}});
            classic.onmessage = function (e) { log(e.data); };
            classic.postMessage(library);
            var modular = new Worker(module, { type: 'module' });
            modular.onmessage = function (e) { log(e.data); };
            modular.onerror = function (e) { log('error:' + e.message); };
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().BeEquivalentTo("page|worker|NetworkError", "module:7");
    }

    [SpecFact]
    [Spec("html", DedicatedScopeUrl, DedicatedScopeSection)]
    public async Task Worker_global_scope_has_worker_members_and_no_dom()
    {
        var worker = DataWorker("""
            var facts = [
                self === globalThis, globalThis instanceof DedicatedWorkerGlobalScope, globalThis instanceof WorkerGlobalScope,
                globalThis instanceof EventTarget, name, typeof window, typeof document, typeof Node, typeof HTMLElement,
                typeof UIEvent, typeof Window, location instanceof WorkerLocation, location.protocol, String(location) === location.href,
                navigator instanceof WorkerNavigator, navigator.userAgent.length > 0, navigator.onLine, navigator.languages === navigator.languages,
                typeof setTimeout, typeof queueMicrotask, typeof structuredClone, typeof console.log, typeof performance.now(),
                typeof crypto.getRandomValues, typeof URL, typeof TextEncoder, typeof TextDecoder, typeof fetch, typeof AbortController,
                typeof Event, typeof ReadableStream, typeof MessageChannel, typeof importScripts, typeof postMessage, typeof close,
                typeof onmessage, typeof onerror, typeof onunhandledrejection, typeof onmessageerror, typeof reportError, typeof WebAssembly.Module];
            postMessage(facts.join('|'));
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}}, { name: 'calc' });
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("true|true|true|true|calc|undefined|undefined|undefined|undefined|undefined|undefined|true|data:|true"
            + "|true|true|true|true|function|function|function|function|number|function|function|function|function|function|function"
            + "|function|function|function|function|function|function|object|object|object|object|function|function");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/timers-and-user-prompts.html#timers", "8.6 Timers")]
    public async Task Worker_timers_follow_real_time_and_do_not_starve_messages()
    {
        var worker = DataWorker("""
            function spin() { setTimeout(spin, 0); }
            spin();
            var start = performance.now();
            while (performance.now() - start < 100) { }
            var set = performance.now();
            // Timers count whole milliseconds, so a 50 ms delay can end up to 1 ms early on this finer clock.
            setTimeout(function () { postMessage('delay:' + (performance.now() - set >= 49)); }, 50);
            onmessage = function (e) { postMessage('reply:' + e.data); };
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onmessage = function (e) { log(e.data); };
            worker.postMessage('ping');
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("reply:ping", "delay:true");
    }

    [SpecFact]
    [Spec("html", WorkersUrl, WorkersSection)]
    public void Constructor_checks_its_arguments()
    {
        using var page = new LoopbackPage(PageUrl);
        page.Run("""
            function name(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            log([name(function () { new Worker('https://exa mple.test:99999/w.js'); }),
                 name(function () { new Worker('w.js', { type: 'shared' }); }),
                 name(function () { new Worker('w.js', { credentials: 'all' }); }),
                 name(function () { Worker('w.js'); }),
                 name(function () { new Worker(); }),
                 Worker.length, typeof Worker.prototype.terminate, Object.getPrototypeOf(Worker.prototype) === EventTarget.prototype].join('|'));
            """);

        page.Log.Should().Equal("SyntaxError|TypeError|TypeError|TypeError|TypeError|1|function|true");
    }

    [SpecFact]
    [Spec("html", RunUrl, RunSection)]
    public async Task A_cross_origin_script_fires_a_plain_error_event()
    {
        using var page = new LoopbackPage(PageUrl);
        page.Run("""
            var worker = new Worker('https://other.test/w.js');
            worker.onerror = function (e) { log([e.type, e.constructor.name, e.isTrusted].join('|')); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("error|Event|true");
    }

    [SpecFact]
    [Spec("html", RunUrl, RunSection)]
    public async Task A_script_with_a_wrong_mime_type_or_status_fails_to_load()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            ctx.Response.StatusCode = path == "/missing.js" ? 404 : 200;
            ctx.Response.ContentType = path == "/plain.js" ? "text/plain" : "text/javascript";
            ctx.Response.OutputStream.Write(Encoding.UTF8.GetBytes("postMessage('ran');"));
        });
        using var page = new LoopbackPage(server.BaseUrl + "/index.html");
        page.Run("""
            ['plain.js', 'missing.js', 'good.js'].forEach(function (url) {
                var worker = new Worker(url);
                worker.onerror = function (e) { log(url + ':' + e.type); };
                worker.onmessage = function (e) { log(url + ':' + e.data); };
            });
            """);

        await page.PumpUntilLogged(3);

        page.Log.Should().BeEquivalentTo("plain.js:error", "missing.js:error", "good.js:ran");
    }

    [SpecFact]
    [Spec("html", ErrorsUrl, ErrorsSection)]
    public async Task A_syntax_error_in_the_script_is_reported_as_an_error_event()
    {
        var worker = DataWorker("var = ;");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onerror = function (e) {
                log([e.constructor.name, e.message.indexOf('SyntaxError') >= 0, e.error === null, e.cancelable].join('|'));
                e.preventDefault();
            };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("ErrorEvent|true|true|true");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", ErrorsUrl, ErrorsSection)]
    public async Task Uncaught_errors_reach_the_worker_object_then_the_page()
    {
        var timer = DataWorker("setTimeout(function () { throw new Error('from timer'); }, 0);");
        var handler = DataWorker("onmessage = function (e) { throw new Error('from onmessage'); };");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            function report(worker, cancel) {
                worker.onerror = function (e) {
                    log('worker:' + e.message + ':' + (e.filename.indexOf('data:') === 0) + ':' + (e.lineno > 0));
                    if (cancel) { e.preventDefault(); }
                };
            }
            report(new Worker({{timer}}), false);
            var handler = new Worker({{handler}});
            report(handler, true);
            handler.postMessage('go');
            window.onerror = function (message) { log('window:' + message); return true; };
            """);

        await page.PumpUntilLogged(3);
        await page.PumpFor(50);

        page.Log.Should().BeEquivalentTo("worker:Uncaught Error: from timer:true:true", "window:Uncaught Error: from timer",
            "worker:Uncaught Error: from onmessage:true:true");
        Array.IndexOf(page.Log, "window:Uncaught Error: from timer")
            .Should().Be(Array.IndexOf(page.Log, "worker:Uncaught Error: from timer:true:true") + 1);
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", ErrorsUrl, ErrorsSection)]
    public async Task An_error_the_worker_handles_does_not_reach_the_page()
    {
        var worker = DataWorker("""
            onerror = function (message) { postMessage('handled:' + message); return true; };
            setTimeout(function () { throw new Error('quiet'); }, 0);
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onerror = function () { log('leaked'); };
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);
        await page.PumpFor(50);

        page.Log.Should().Equal("handled:Uncaught Error: quiet");
    }

    [SpecFact]
    [Spec("html", ImportUrl, ImportSection)]
    public async Task ImportScripts_runs_scripts_in_order_and_throws_NetworkError_on_failure()
    {
        var first = "data:text/javascript," + Uri.EscapeDataString("var order = ['a'];");
        var second = "data:application/javascript," + Uri.EscapeDataString("order.push('b');");
        var plain = "data:text/plain," + Uri.EscapeDataString("order.push('plain');");
        var throwing = "data:text/javascript," + Uri.EscapeDataString("throw new RangeError('x');");
        var worker = DataWorker($$"""
            importScripts('{{first}}', '{{second}}');
            var failure, thrown;
            try { importScripts('{{plain}}'); } catch (e) { failure = e.name; }
            try { importScripts('{{throwing}}'); } catch (e) { thrown = e.name; }
            importScripts();
            postMessage([order.join(','), failure, thrown].join('|'));
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("a,b|NetworkError|RangeError");
    }

    [SpecFact]
    [Spec("html", ImportUrl, ImportSection)]
    public async Task ImportScripts_shares_globals_and_defers_microtasks_to_the_end_of_the_caller()
    {
        var library = "data:text/javascript," + Uri.EscapeDataString("let shared = 'lexical'; order.push('import');");
        var worker = DataWorker($$"""
            var order = [];
            Promise.resolve().then(function () { order.push('micro'); postMessage(order.join(',') + '|' + shared); });
            importScripts('{{library}}');
            order.push('sync');
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("import,sync,micro|lexical");
    }

    [SpecFact]
    [Spec("fetch", "https://fetch.spec.whatwg.org/#concept-cors-check", "CORS check")]
    public async Task Worker_fetch_reads_cross_origin_responses_only_through_cors()
    {
        await using var other = await LocalServer.Start(ctx =>
        {
            if (ctx.Request.Url!.AbsolutePath == "/open")
            {
                ctx.Response.Headers["Access-Control-Allow-Origin"] = ctx.Request.Headers["Origin"];
            }

            ctx.Response.OutputStream.Write(Encoding.UTF8.GetBytes("origin=" + ctx.Request.Headers["Origin"] + " referer=" + ctx.Request.Headers["Referer"]));
        });
        await using var server = await LocalServer.Start(ctx =>
        {
            ctx.Response.ContentType = "text/javascript";
            ctx.Response.OutputStream.Write(Encoding.UTF8.GetBytes($$"""
                function read(path) {
                  return fetch('{{other.BaseUrl}}' + path).then(function (r) { return r.type + ':' + r.status; }, function (e) { return e.name; });
                }
                Promise.all([read('/closed'), read('/open').then(function () {
                  return fetch('{{other.BaseUrl}}/open').then(function (r) { return r.text(); });
                })]).then(function (results) { postMessage(results.join('|')); });
                """));
        });
        using var page = new LoopbackPage(server.BaseUrl + "/index.html");
        page.Run("""
            var worker = new Worker('scripts/worker.js');
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal($"TypeError|origin={server.BaseUrl} referer={server.BaseUrl}/");
    }

    [SpecFact]
    [Spec("fetch", "https://fetch.spec.whatwg.org/#scheme-fetch", "Scheme fetch")]
    public async Task Worker_fetch_reads_its_own_blob_urls_and_not_a_cross_origin_one()
    {
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var pageUrl = URL.createObjectURL(new Blob(['from page'], { type: 'text/plain' }));
            var worker = new Worker({{DataWorker("""
                onmessage = function (e) {
                  var own = URL.createObjectURL(new Blob(['from worker'], { type: 'text/x-own' }));
                  Promise.all([
                    fetch(own).then(function (r) { return r.text().then(function (t) { return r.headers.get('content-type') + ':' + t; }); }),
                    fetch(e.data).then(function () { return 'read'; }, function (err) { return err.name; }),
                  ]).then(function (results) { postMessage(results.join('|')); });
                };
                """)}});
            worker.onmessage = function (e) { log(e.data); };
            worker.postMessage(pageUrl);
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("text/x-own:from worker|TypeError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/workers.html#terminate-a-worker", "terminate a worker")]
    public async Task Terminating_a_worker_closes_its_unread_response_body()
    {
        var closed = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            if (ctx.Request.Url!.AbsolutePath == "/worker.js")
            {
                ctx.Response.ContentType = "text/javascript";
                ctx.Response.OutputStream.Write(Encoding.UTF8.GetBytes("fetch('/endless').then(function () { postMessage('headers'); });"));
                return;
            }

            ctx.Response.SendChunked = true;
            try
            {
                for (var i = 0; i < 400; i++)
                {
                    await ctx.Response.OutputStream.WriteAsync(new byte[16 * 1024]);
                    await ctx.Response.OutputStream.FlushAsync();
                    await Task.Delay(25);
                }
            }
            catch (Exception ex) when (ex is System.Net.HttpListenerException or IOException or ObjectDisposedException)
            {
                closed.TrySetResult();
            }
        });
        using var page = new LoopbackPage(server.BaseUrl + "/index.html");
        page.Run("""
            var worker = new Worker('/worker.js');
            worker.onmessage = function (e) { log(e.data); worker.terminate(); };
            """);
        await page.PumpUntilLogged(1);

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#concept-origin-opaque", "opaque origin")]
    public async Task Opaque_origin_workers_cannot_read_each_others_blob_urls()
    {
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var owner = new Worker({{DataWorker("postMessage(URL.createObjectURL(new Blob(['secret'])));")}});
            var reader = new Worker({{DataWorker("""
                onmessage = function (e) {
                  fetch(e.data).then(function (r) { return r.text(); }).then(function (t) { postMessage('read:' + t); }, function (err) { postMessage(err.name); });
                };
                """)}});
            owner.onmessage = function (e) { reader.postMessage(e.data); };
            reader.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("TypeError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#concept-origin-opaque", "opaque origin")]
    public async Task A_data_worker_cannot_read_a_file_page_blob_url()
    {
        using var page = new LoopbackPage("file:///tmp/page.html");
        page.Run($$"""
            var url = URL.createObjectURL(new Blob(['secret']));
            var reader = new Worker({{DataWorker("""
                onmessage = function (e) {
                  fetch(e.data).then(function (r) { return r.text(); }).then(function (t) { postMessage('read:' + t); }, function (err) { postMessage(err.name); });
                };
                """)}});
            reader.onmessage = function (e) { log(e.data); };
            reader.postMessage(url);
            fetch(url).then(function (r) { return r.text(); }).then(function (t) { log('page:' + t); }, function (err) { log('page:' + err.name); });
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().BeEquivalentTo("page:secret", "TypeError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#concept-origin-opaque", "opaque origin")]
    public async Task An_opaque_origin_module_worker_imports_its_own_blob_module()
    {
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{DataWorker("""
                var url = URL.createObjectURL(new Blob(['export default 5;'], { type: 'text/javascript' }));
                import(url).then(function (m) { postMessage('module:' + m.default); }, function (err) { postMessage(err.name); });
                """)}}, { type: 'module' });
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("module:5");
    }

    [SpecFact]
    [Spec("ecma262", "https://tc39.es/ecma262/#sec-ContinueDynamicImport", "16.2.1.9")]
    public async Task A_worker_import_after_boot_settles_from_the_worker_event_loop()
    {
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{DataWorker("""
                onmessage = function () {
                    var url = URL.createObjectURL(new Blob(['export default 7;'], { type: 'text/javascript' }));
                    import(url).then(function (m) { postMessage('module:' + m.default); }, function (err) { postMessage(err.name); });
                };
                postMessage('booted');
                """)}}, { type: 'module' });
            worker.onmessage = function (e) { log(e.data); if (e.data === 'booted') { worker.postMessage('go'); } };
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("booted", "module:7");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/workers.html#run-a-worker", "10.2.4")]
    public async Task A_module_worker_awaiting_an_import_still_handles_messages()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await LocalServer.Start(async ctx =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            if (path == "/held.js")
            {
                await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }

            var body = path switch
            {
                "/worker.js" => "onmessage = function (e) { postMessage('pong:' + e.data); }; await import('/held.js'); postMessage('imported');",
                _ => "export default 1;",
            };
            ctx.Response.ContentType = "text/javascript";
            var bytes = System.Text.Encoding.UTF8.GetBytes(body);
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var worker = new Worker('/worker.js', { type: 'module' });
            worker.onmessage = function (e) { log(e.data); };
            worker.postMessage('ping');
            """);

        try
        {
            await page.PumpUntilLogged(1);
        }
        finally
        {
            release.TrySetResult();
        }

        await page.PumpUntilLogged(2);
        page.Log.Should().Equal("pong:ping", "imported");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/workers.html#run-a-worker", "10.2.4")]
    public async Task A_module_worker_error_after_top_level_await_fires_error_at_the_worker()
    {
        var worker = DataWorker("await Promise.resolve(); throw new Error('late');");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}}, { type: 'module' });
            worker.onerror = function (e) { log('error:' + (e.message.indexOf('late') >= 0)); e.preventDefault(); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("error:true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/workers.html#terminate-a-worker", "10.2.4")]
    public async Task Terminating_a_module_worker_while_its_graph_loads_leaves_the_page_idle()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await LocalServer.Start(async ctx =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            if (path == "/held.js")
            {
                await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }

            ctx.Response.ContentType = "text/javascript";
            var bytes = System.Text.Encoding.UTF8.GetBytes(path == "/worker.js" ? "import '/held.js'; postMessage('ran');" : "");
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        try
        {
            page.Run("""
                var worker = new Worker('/worker.js', { type: 'module' });
                worker.onmessage = function (e) { log(e.data); };
                """);
            await page.PumpUntil(() => page.Session.HasPendingHostAsyncWork);

            page.Run("worker.terminate();");

            await page.PumpUntil(() => !page.Session.HasPendingHostAsyncWork);
            page.Log.Should().BeEmpty();
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#Exposed", "3.3.7")]
    public async Task Window_only_members_are_absent_in_a_worker()
    {
        const string probe = "['timing' in performance, 'navigation' in performance, "
            + "'setMatrixValue' in DOMMatrix.prototype, 'toJSON' in performance].join()";
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            log({{probe}});
            var worker = new Worker({{DataWorker("postMessage(" + probe + ");")}});
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("true,true,true,true", "false,false,false,true");
    }

    [SpecFact]
    [Spec("html", ScopeUrl, ScopeSection)]
    public async Task Fetch_in_a_worker_resolves_against_the_worker_script()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            ctx.Response.ContentType = "text/javascript";
            var body = path == "/scripts/worker.js"
                ? "fetch('data.txt').then(function (r) { return r.text(); }).then(function (t) { postMessage([t, new Request('x').url === location.origin + '/scripts/x', location.pathname].join('|')); });"
                : "from " + path;
            ctx.Response.OutputStream.Write(Encoding.UTF8.GetBytes(body));
        });
        using var page = new LoopbackPage(server.BaseUrl + "/index.html");
        page.Run("""
            var worker = new Worker('scripts/worker.js');
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("from /scripts/data.txt|true|/scripts/worker.js");
    }

    [SpecFact]
    [Spec("fetch", "https://fetch.spec.whatwg.org/#http-redirect-fetch", "4.4 HTTP-redirect fetch")]
    public async Task A_redirect_loop_fails_the_worker_script_fetch()
    {
        var requests = 0;
        await using var server = await LocalServer.Start(ctx =>
        {
            Interlocked.Increment(ref requests);
            ctx.Response.StatusCode = 302;
            ctx.Response.Headers["Location"] = "/loop.js";
        });
        using var page = new LoopbackPage(server.BaseUrl + "/index.html");
        page.Run("""
            var worker = new Worker('loop.js');
            worker.onerror = function (e) { log(e.type); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("error");
        Volatile.Read(ref requests).Should().Be(21);
    }

    [SpecFact]
    [Spec("html", ImportUrl, ImportSection)]
    public async Task Module_workers_import_modules_and_reject_importScripts()
    {
        var dependency = "data:text/javascript," + Uri.EscapeDataString("export const value = 42;");
        var worker = DataWorker($$"""
            import { value } from '{{dependency}}';
            var failure;
            try { importScripts('{{dependency}}'); } catch (e) { failure = e.name; }
            const dynamic = await import('{{dependency}}');
            postMessage([value, dynamic.value, failure, typeof self.name].join('|'));
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}}, { type: 'module' });
            worker.onmessage = function (e) { log(e.data); };
            worker.onerror = function (e) { log('error:' + e.message); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("42|42|TypeError|string");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#fetch-a-single-module-script", "8.1.4.2")]
    public async Task A_module_worker_imports_json_and_rejects_css_and_mistyped_modules()
    {
        static string Data(string type, string body) => "data:" + type + "," + Uri.EscapeDataString(body);
        var json = Data("application/json", "{\"v\":7}");
        var plainJson = Data("text/plain", "{\"v\":7}");
        var css = Data("text/css", "p { color: red; }");
        var plainScript = Data("text/plain", "export const v = 7;");
        var worker = DataWorker($$"""
            const settle = p => p.then(m => String(m.default ? m.default.v : m.v), e => e.name);
            const results = await Promise.all([
                settle(import('{{json}}', { with: { type: 'json' } })),
                settle(import('{{plainJson}}', { with: { type: 'json' } })),
                settle(import('{{css}}', { with: { type: 'css' } })),
                settle(import('{{plainScript}}')),
            ]);
            postMessage(results.join('|'));
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}}, { type: 'module' });
            worker.onmessage = function (e) { log(e.data); };
            worker.onerror = function (e) { log('error:' + e.message); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("7|TypeError|TypeError|TypeError");
    }

    [SpecFact]
    [Spec("html", ErrorsUrl, ErrorsSection)]
    public async Task Unbounded_recursion_in_a_worker_is_a_RangeError()
    {
        var worker = DataWorker("""
            function deep() { return deep() + 1; }
            try { deep(); } catch (e) { postMessage(e.name); }
            deep();
            """);
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onmessage = function (e) { log('caught:' + e.data); };
            worker.onerror = function (e) { log('error:' + (e.message.indexOf('RangeError') >= 0)); e.preventDefault(); };
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("caught:RangeError", "error:true");
    }

    [SpecFact]
    [Spec("html", TransferUrl, TransferSection)]
    public async Task A_deeply_nested_message_fails_without_crashing()
    {
        var worker = DataWorker("onmessage = function (e) { postMessage('got:' + e.data); };");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onmessage = function (e) { log(e.data); };
            var nested = [];
            for (var i = 0; i < 200000; i++) { nested = [nested]; }
            var failure = 'none';
            try { worker.postMessage(nested); } catch (e) { failure = e.name; }
            log(failure);
            worker.postMessage('small');
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("RangeError", "got:small");
    }

    private const string StressSource = """
        async function stress(n, who) {
            var errors = [], ok = 0;
            var abc = 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad';
            for (var i = 0; i < n; i++) {
                try {
                    var url = new URL('../p/' + i + '?q=' + who + '#h', 'https://example.test/a/b/');
                    var text = new TextDecoder().decode(new TextEncoder().encode('é' + i + who));
                    var digest = Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode('abc'))))
                        .map(function (b) { return b.toString(16).padStart(2, '0'); }).join('');
                    var blob = new Blob(['x' + i, who], { type: 'text/plain' });
                    var stream = new ReadableStream({ start: function (c) { c.enqueue(i); c.enqueue(who); c.close(); } });
                    var reader = stream.getReader(), chunks = [];
                    for (var r = await reader.read(); !r.done; r = await reader.read()) { chunks.push(r.value); }
                    var channel = new MessageChannel();
                    var echoed = await new Promise(function (resolve) {
                        channel.port2.onmessage = function (e) { resolve(e.data); };
                        channel.port1.postMessage({ i: i, who: who, list: [i, who] });
                    });
                    var clone = structuredClone({ point: new DOMPoint(i, 2), blob: blob, map: new Map([[i, who]]), bytes: new Uint8Array([i & 255]) });
                    var teed = new ReadableStream({ start: function (c) { c.enqueue(who); c.close(); } });
                    for (var t = 0; t < 260; t++) { teed = teed.tee()[0]; }
                    var controller = new AbortController();
                    var dependent = AbortSignal.any([controller.signal]);
                    controller.abort(who);
                    var facts = [
                        url.href === 'https://example.test/a/p/' + i + '?q=' + who + '#h', text === 'é' + i + who, digest === abc,
                        (await blob.text()) === 'x' + i + who, chunks.join(',') === i + ',' + who,
                        echoed.i === i && echoed.list[1] === who, clone.point.x === i, (await clone.blob.text()) === 'x' + i + who,
                        clone.map.get(i) === who, clone.bytes[0] === (i & 255), ('e\u0301' + i).normalize('NFC') === 'é' + i,
                        (await teed.getReader().read()).value === who, dependent.reason === who,
                        (await new Response('r' + i, { headers: { 'x-who': who } }).clone().text()) === 'r' + i];
                    if (facts.every(function (f) { return f === true; })) { ok++; } else { errors.push(i + ':' + facts.join(',')); }
                } catch (e) {
                    errors.push(i + ':' + e.name + ':' + e.message);
                }
            }
            return who + ':' + ok + ':' + errors.slice(0, 3).join(' / ');
        }
        """;

    [SpecFact]
    [Spec("html", RunUrl, RunSection)]
    public async Task Workers_and_the_page_use_shared_web_apis_at_the_same_time()
    {
        const int Iterations = 150;
        var worker = DataWorker(StressSource + "onmessage = async function (e) { postMessage(await stress(e.data.n, e.data.who)); };");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            {{StressSource}}
            for (var w = 0; w < 4; w++) {
                var worker = new Worker({{worker}});
                worker.onmessage = function (e) { log(e.data); };
                worker.onerror = function (e) { log('error:' + e.message); };
                worker.postMessage({ n: {{Iterations}}, who: 'w' + w });
            }
            stress({{Iterations}}, 'page').then(log);
            """);

        await page.PumpUntilLogged(5, timeoutMs: 60_000);

        page.Log.Should().BeEquivalentTo(
            $"page:{Iterations}:", $"w0:{Iterations}:", $"w1:{Iterations}:", $"w2:{Iterations}:", $"w3:{Iterations}:");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", WorkersUrl, WorkersSection)]
    public void A_page_cannot_start_unbounded_worker_threads()
    {
        var worker = DataWorker("");
        using var page = new LoopbackPage(PageUrl);
        page.Run($$"""
            var made = 0, failure = 'none';
            try {
                for (var i = 0; i < 1000; i++) { new Worker({{worker}}); made++; }
            } catch (e) { failure = e.name; }
            log(made + '|' + failure);
            """);

        page.Log.Should().Equal("64|QuotaExceededError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/comms.html#dom-messageevent-initmessageevent", "9.2 The MessageEvent interface")]
    public void InitMessageEvent_sets_the_fields_of_an_event()
    {
        using var page = new LoopbackPage(PageUrl);
        page.Run("""
            var e = new MessageEvent('x');
            var channel = new MessageChannel();
            e.initMessageEvent('message', true, true, { n: 1 }, 'https://a.test', 'id', null, [channel.port1]);
            log([e.type, e.bubbles, e.cancelable, e.data.n, e.origin, e.lastEventId, String(e.source), e.ports.length, e.ports[0] === channel.port1].join('|'));
            """);

        page.Log.Should().Equal("message|true|true|1|https://a.test|id|null|1|true");
    }
}
