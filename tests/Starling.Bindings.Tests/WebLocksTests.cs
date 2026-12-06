// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class WebLocksTests
{
    private const string Spec = "web-locks";
    private const string Base = "https://w3c.github.io/web-locks/";

    private readonly BroadcastChannelHub _hub = new();
    private readonly LockRegistry _locks = new();

    private SharedHostWindow Open(string url) => new(url, _hub, _locks, new WebStorage(), new Js.Hosting.IndexedDb.IndexedDbStorage(new Js.Hosting.IndexedDb.InMemoryIndexedDbStore()));

    [SpecFact]
    [Spec(Spec, Base + "#api-lock-manager-request", "3.3 request()")]
    public void Exclusive_requests_are_granted_in_order_across_windows()
    {
        using var a = Open("https://a.test/");
        using var b = Open("https://a.test/other");
        a.Run("""
            var releaseFirst;
            navigator.locks.request('r', function (lock) {
                log('a1 ' + lock.name + ' ' + lock.mode + ' ' + (lock instanceof Lock));
                return new Promise(function (resolve) { releaseFirst = resolve; });
            }).then(function (value) { log('a1 done ' + value); });
            """);
        b.Run("navigator.locks.request('r', function () { log('b granted'); return 'b'; }).then(function (v) { log('b done ' + v); });");
        a.Run("navigator.locks.request('r', function () { log('a2 granted'); });");
        SharedHostWindow.Pump(a, b);

        a.Log.Should().Equal("a1 r exclusive true");
        b.Log.Should().BeEmpty();

        a.Run("releaseFirst('x');");
        SharedHostWindow.Pump(a, b);

        a.Log.Should().Equal("a1 r exclusive true", "a1 done x", "a2 granted");
        b.Log.Should().Equal("b granted", "b done b");
    }

    [SpecFact]
    [Spec(Spec, Base + "#lock-request-queue", "2.3 Lock request queue")]
    public void Shared_locks_run_together_and_an_exclusive_waits_for_all_of_them()
    {
        using var a = Open("https://a.test/");
        a.Run("""
            var done = [];
            function hold(label, mode) {
                navigator.locks.request('r', { mode: mode }, function (lock) {
                    log(label + ' ' + lock.mode);
                    return new Promise(function (resolve) { done.push(resolve); });
                });
            }
            hold('s1', 'shared');
            hold('s2', 'shared');
            hold('x', 'exclusive');
            hold('s3', 'shared');
            """);
        SharedHostWindow.Pump(a);
        a.Log.Should().Equal("s1 shared", "s2 shared");

        a.Run("done.shift()(); done.shift()();");
        SharedHostWindow.Pump(a);
        a.Log.Should().Equal("s1 shared", "s2 shared", "x exclusive");

        a.Run("done.shift()();");
        SharedHostWindow.Pump(a);
        a.Log.Should().Equal("s1 shared", "s2 shared", "x exclusive", "s3 shared");
    }

    [SpecFact]
    [Spec(Spec, Base + "#api-lock-manager-request", "3.3 request()")]
    public void Invalid_option_combinations_reject_before_queueing()
    {
        using var a = Open("https://a.test/");
        a.Run("""
            function attempt(label, run) {
                try { run().then(function () { log(label + ' resolved'); }, function (e) { log(label + ' ' + e.name); }); }
                catch (e) { log(label + ' threw ' + e.name); }
            }
            var cb = function () {};
            var aborted = AbortController ? new AbortController() : null;
            aborted.abort('why');
            attempt('dash', function () { return navigator.locks.request('-x', cb); });
            attempt('steal+ifAvailable', function () { return navigator.locks.request('x', { steal: true, ifAvailable: true }, cb); });
            attempt('steal+shared', function () { return navigator.locks.request('x', { steal: true, mode: 'shared' }, cb); });
            attempt('signal+steal', function () { return navigator.locks.request('x', { steal: true, signal: new AbortController().signal }, cb); });
            attempt('signal+ifAvailable', function () { return navigator.locks.request('x', { ifAvailable: true, signal: new AbortController().signal }, cb); });
            attempt('bad mode', function () { return navigator.locks.request('x', { mode: 'other' }, cb); });
            attempt('no callback', function () { return navigator.locks.request('x', {}, 5); });
            navigator.locks.request('x', { signal: aborted.signal }, cb).catch(function (r) { log('aborted ' + r); });
            navigator.locks.query().then(function (s) { log('queued ' + (s.held.length + s.pending.length)); });
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal(
            "dash NotSupportedError", "steal+ifAvailable NotSupportedError", "steal+shared NotSupportedError",
            "signal+steal NotSupportedError", "signal+ifAvailable NotSupportedError", "bad mode TypeError",
            "no callback TypeError", "aborted why", "queued 0");
    }

    [SpecFact]
    [Spec(Spec, Base + "#api-lock-manager-request", "3.3 request()")]
    public void IfAvailable_gets_null_when_the_lock_is_held()
    {
        using var a = Open("https://a.test/");
        a.Run("""
            navigator.locks.request('r', function () { return new Promise(function () {}); });
            navigator.locks.request('r', { ifAvailable: true }, function (lock) { log('busy ' + lock); return 1; })
                .then(function (v) { log('busy result ' + v); });
            navigator.locks.request('free', { ifAvailable: true }, function (lock) { log('free ' + lock.name); });
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("busy null", "busy result 1", "free free");
    }

    [SpecFact]
    [Spec("storage", "https://storage.spec.whatwg.org/#obtain-a-storage-key", "obtain a storage key")]
    [DataRow("file:///tmp/a.html", "file:///tmp/a.html?reloaded", "null")]
    [DataRow("file:///tmp/a.html", "file:///tmp/b.html", "r")]
    public void File_pages_share_locks_only_for_the_same_file(string first, string second, string granted)
    {
        using var a = Open(first);
        using var b = Open(second);
        a.Run("navigator.locks.request('r', function () { return new Promise(function () {}); });");
        SharedHostWindow.Pump(a);
        b.Run("navigator.locks.request('r', { ifAvailable: true }, function (lock) { log(lock === null ? 'null' : lock.name); });");

        SharedHostWindow.Pump(b);

        b.Log.Should().Equal(granted);
    }

    [SpecFact]
    [Spec(Spec, Base + "#snatch-a-lock", "3.3 request() steal")]
    public void Steal_rejects_the_holder_and_takes_the_lock_first()
    {
        using var a = Open("https://a.test/");
        using var b = Open("https://a.test/");
        a.Run("""
            navigator.locks.request('r', function () { log('a granted'); return new Promise(function () {}); })
                .catch(function (e) { log('a ' + e.name); });
            navigator.locks.request('r', function () { log('a waiting granted'); });
            """);
        SharedHostWindow.Pump(a, b);
        b.Run("navigator.locks.request('r', { steal: true }, function () { log('b stole'); });");
        SharedHostWindow.Pump(a, b);

        a.Log.Should().Equal("a granted", "a AbortError", "a waiting granted");
        b.Log.Should().Equal("b stole");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-lockoptions-signal", "3.3 request() signal")]
    public void Aborting_a_pending_request_rejects_it_and_lets_the_next_one_run()
    {
        using var a = Open("https://a.test/");
        a.Run("""
            var release, controller = new AbortController();
            navigator.locks.request('r', function () { return new Promise(function (r) { release = r; }); });
            navigator.locks.request('r', { signal: controller.signal }, function () { log('aborted one granted'); })
                .catch(function (e) { log('rejected ' + e.name); });
            navigator.locks.request('r', function () { log('next granted'); });
            controller.abort();
            """);
        SharedHostWindow.Pump(a);
        a.Run("release();");
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("rejected AbortError", "next granted");
    }

    [SpecFact]
    [Spec(Spec, Base + "#api-lock-manager-query", "3.4 query()")]
    public void Query_reports_held_and_pending_locks_of_the_origin_only()
    {
        using var a = Open("https://a.test/");
        using var b = Open("https://a.test/");
        using var other = Open("https://b.test/");
        a.Run("navigator.locks.request('r', { mode: 'shared' }, function () { return new Promise(function () {}); });");
        b.Run("navigator.locks.request('r', function () {});");
        other.Run("navigator.locks.request('elsewhere', function () { return new Promise(function () {}); });");
        SharedHostWindow.Pump(a, b, other);
        b.Run("""
            navigator.locks.query().then(function (s) {
                var describe = function (l) { return l.name + ':' + l.mode + ':' + (typeof l.clientId === 'string' && l.clientId.length > 0); };
                log('held ' + s.held.map(describe).join(','));
                log('pending ' + s.pending.map(describe).join(','));
                log('distinct ' + (s.held[0].clientId !== s.pending[0].clientId));
            });
            """);
        SharedHostWindow.Pump(a, b, other);

        b.Log.Should().Equal("held r:shared:true", "pending r:exclusive:true", "distinct true");
    }

    [SpecFact]
    [Spec(Spec, Base + "#lock-lifetime", "2.2 Lock lifetime")]
    public void Disposing_a_session_releases_its_locks_and_drops_its_requests()
    {
        using var b = Open("https://a.test/");
        var a = Open("https://a.test/");
        a.Run("""
            navigator.locks.request('r', function () { return new Promise(function () {}); });
            navigator.locks.request('r', function () { log('a second'); });
            """);
        SharedHostWindow.Pump(a, b);
        b.Run("navigator.locks.request('r', function () { log('b granted'); });");
        SharedHostWindow.Pump(a, b);
        b.Log.Should().BeEmpty();

        a.Dispose();
        SharedHostWindow.Pump(b);

        b.Log.Should().Equal("b granted");
        _locks.Snapshot(KeyOf("https://a.test/")).Held.Should().BeEmpty();
    }

    [SpecFact]
    [Spec(Spec, Base + "#api-lock-manager", "3.2 LockManager")]
    public void Interfaces_follow_web_idl()
    {
        using var a = Open("https://a.test/");
        a.Run("""
            function code(run) { try { run(); return 'ok'; } catch (e) { return e.name; } }
            log([
                navigator.locks instanceof LockManager, navigator.locks === navigator.locks,
                Object.prototype.toString.call(navigator.locks), code(function () { new LockManager(); }),
                code(function () { new Lock(); }), LockManager.prototype.request.length, typeof Object.getOwnPropertyDescriptor(Lock.prototype, 'mode').get
            ].join('|'));
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("true|true|[object LockManager]|TypeError|TypeError|2|function");
    }

    [SpecFact]
    [Spec(Spec, Base + "#api-lock-manager-request", "3.3 request()")]
    public void An_opaque_origin_has_no_lock_manager()
    {
        using var a = Open("about:blank");
        a.Run("""
            navigator.locks.request('r', function () { log('granted'); }).catch(function (e) { log('request ' + e.name); });
            navigator.locks.query().catch(function (e) { log('query ' + e.name); });
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("request SecurityError", "query SecurityError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#api-lock-manager-request", "3.3 request()")]
    public void A_frame_window_waits_for_its_parents_lock()
    {
        using var a = Open("https://a.test/");
        a.Run("""
            var release;
            navigator.locks.request('r', function () { log('top granted'); return new Promise(function (r) { release = r; }); });
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            frame.contentWindow.navigator.locks.request('r', function (lock) { log('frame granted ' + lock.name); });
            """);
        SharedHostWindow.Pump(a);
        a.Log.Should().Equal("top granted");

        a.Run("release();");
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("top granted", "frame granted r");
    }

    [SpecFact]
    [Spec(Spec, Base + "#lock-lifetime", "2.2 Lock lifetime")]
    public void Removing_a_frame_releases_its_locks_and_closes_its_channels()
    {
        using var a = Open("https://a.test/");
        a.Run("""
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            var child = frame.contentWindow;
            child.navigator.locks.request('L', function () { log('frame holds'); return new child.Promise(function () {}); });
            child.navigator.locks.request('L', function () { log('frame second'); });
            var inFrame = new child.BroadcastChannel('c');
            inFrame.onmessage = function () { log('frame got message'); };
            """);
        SharedHostWindow.Pump(a);
        a.Run("""
            frame.remove();
            var late = new child.BroadcastChannel('c');
            late.onmessage = function () { log('late frame channel got message'); };
            late.postMessage('from detached');
            new BroadcastChannel('c').postMessage('hello');
            navigator.locks.request('L', function () { log('top granted'); });
            LockManager.prototype.request.call(child.navigator.locks, 'M', function () {}).catch(function (e) { log('detached request ' + e.name); });
            navigator.locks.query().then(function (s) { log('held ' + s.held.length + ' pending ' + s.pending.length); });
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("frame holds", "detached request InvalidStateError", "held 1 pending 0", "top granted");
    }

    [SpecFact]
    [Spec(Spec, Base + "#lock-lifetime", "2.2 Lock lifetime")]
    public void Removing_a_frame_releases_the_locks_of_frames_nested_in_it()
    {
        using var a = Open("https://a.test/");
        a.Run("""
            var outer = document.createElement('iframe');
            document.body.appendChild(outer);
            var inner = outer.contentDocument.createElement('iframe');
            outer.contentDocument.body.appendChild(inner);
            var grandchild = inner.contentWindow;
            grandchild.navigator.locks.request('L', function () { log('nested holds'); return new grandchild.Promise(function () {}); });
            """);
        SharedHostWindow.Pump(a);
        a.Run("navigator.locks.query().then(function (s) { log('held ' + s.held.length + ' pending ' + s.pending.length); });");
        SharedHostWindow.Pump(a);
        a.Run("""
            outer.remove();
            navigator.locks.request('L', function () { log('top granted'); });
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("nested holds", "held 1 pending 0", "top granted");
    }

    [SpecFact]
    [Spec(Spec, Base + "#lock-lifetime", "2.2 Lock lifetime")]
    public void Navigating_a_frame_releases_the_locks_of_its_old_document()
    {
        var page = Path.Combine(Path.GetTempPath(), $"pfs-next-{Guid.NewGuid():N}.html");
        File.WriteAllText(page, "<!doctype html><p>next</p>");
        try
        {
            using var a = Open("https://a.test/");
            a.Run("""
                var frame = document.createElement('iframe');
                document.body.appendChild(frame);
                var child = frame.contentWindow;
                child.navigator.locks.request('L', function () { return new child.Promise(function () {}); });
                var inFrame = new child.BroadcastChannel('c');
                inFrame.onmessage = function () { log('old document got message'); };
                """);
            SharedHostWindow.Pump(a);
            a.Run("frame.onload = function () { log('loaded'); }; frame.src = " + System.Text.Json.JsonSerializer.Serialize(new Uri(page).AbsoluteUri) + ";");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!a.Log.Contains("loaded") && clock.Elapsed < TimeSpan.FromSeconds(20))
            {
                if (!a.Session.PumpOnce())
                {
                    Thread.Yield();
                }
            }

            a.Run("""
                new BroadcastChannel('c').postMessage('hello');
                navigator.locks.request('L', function () { log('top granted'); });
                """);
            SharedHostWindow.Pump(a);

            a.Log.Should().Equal("loaded", "top granted");
        }
        finally
        {
            File.Delete(page);
        }
    }

    [SpecFact]
    [Spec(Spec, Base + "#lock-lifetime", "2.2 Lock lifetime")]
    public void Clearing_markup_that_holds_a_frame_releases_its_locks()
    {
        using var a = Open("https://a.test/");
        a.Run("""
            var holder = document.createElement('div');
            document.body.appendChild(holder);
            var frame = document.createElement('iframe');
            holder.appendChild(frame);
            var child = frame.contentWindow;
            child.navigator.locks.request('L', function () { return new child.Promise(function () {}); });
            """);
        SharedHostWindow.Pump(a);
        a.Run("""
            document.body.innerHTML = '';
            navigator.locks.request('L', function () { log('top granted'); });
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("top granted");
    }

    [SpecFact]
    [Spec(Spec, Base + "#lock-lifetime", "2.2 Lock lifetime")]
    public void Disposing_a_page_releases_the_locks_and_channels_of_its_frames()
    {
        using var b = Open("https://a.test/other");
        var a = Open("https://a.test/");
        a.Run("""
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            var child = frame.contentWindow;
            child.navigator.locks.request('L', function () { return new child.Promise(function () {}); });
            new child.BroadcastChannel('c');
            """);
        SharedHostWindow.Pump(a);
        _hub.Count.Should().Be(1);

        a.Dispose();
        b.Run("navigator.locks.request('L', function () { log('b granted'); });");
        SharedHostWindow.Pump(b);

        _hub.Count.Should().Be(0);
        b.Log.Should().Equal("b granted");
    }

    [SpecFact]
    [Spec(Spec, Base + "#lock-lifetime", "2.2 Lock lifetime")]
    public void Navigating_a_frame_releases_the_locks_of_frames_nested_in_its_old_document()
    {
        var page = Path.Combine(Path.GetTempPath(), $"pfs-next-{Guid.NewGuid():N}.html");
        File.WriteAllText(page, "<!doctype html><p>next</p>");
        try
        {
            using var a = Open("https://a.test/");
            a.Run("""
                var outer = document.createElement('iframe');
                document.body.appendChild(outer);
                var inner = outer.contentDocument.createElement('iframe');
                outer.contentDocument.body.appendChild(inner);
                var grandchild = inner.contentWindow;
                grandchild.navigator.locks.request('L', function () { return new grandchild.Promise(function () {}); });
                """);
            SharedHostWindow.Pump(a);
            a.Run("outer.onload = function () { log('loaded'); }; outer.src = " + System.Text.Json.JsonSerializer.Serialize(new Uri(page).AbsoluteUri) + ";");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!a.Log.Contains("loaded") && clock.Elapsed < TimeSpan.FromSeconds(20))
            {
                if (!a.Session.PumpOnce())
                {
                    Thread.Yield();
                }
            }

            a.Run("navigator.locks.request('L', function () { log('top granted'); });");
            SharedHostWindow.Pump(a);

            a.Log.Should().Equal("loaded", "top granted");
        }
        finally
        {
            File.Delete(page);
        }
    }

    private static StorageKey KeyOf(string url)
    {
        var parsed = Starling.Url.UrlParser.Parse(url).Value;
        return StorageKey.For(Starling.Url.Origin.Of(parsed), parsed)!;
    }
}
