// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>The <c>Headers</c>, <c>Request</c> and <c>Response</c> classes and their bodies.</summary>
[TestClass]
public sealed class FetchApiTests
{
    private const string Fetch = "fetch";
    private const string RequestUrl = "https://fetch.spec.whatwg.org/#request-class";
    private const string RequestSection = "Request class";
    private const string ResponseUrl = "https://fetch.spec.whatwg.org/#response-class";
    private const string ResponseSection = "Response class";
    private const string BodyUrl = "https://fetch.spec.whatwg.org/#body-mixin";
    private const string BodySection = "Body mixin";

    [SpecFact]
    [Spec(Fetch, RequestUrl, RequestSection)]
    public void A_request_has_the_standard_defaults()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/dir/");
        page.Run("""
            var r = new Request('x');
            log([r.method, r.url, r.mode, r.credentials, r.cache, r.redirect, r.referrer, r.referrerPolicy,
                r.destination, r.integrity, r.keepalive, r.duplex, r.signal instanceof AbortSignal, r.body, r.bodyUsed].join(','));
            """);

        page.Log.Should().Equal("GET,http://127.0.0.1:1/dir/x,cors,same-origin,default,follow,about:client,,,,false,half,true,,false");
    }

    [SpecFact]
    [Spec(Fetch, RequestUrl, RequestSection)]
    [DataRow("{ mode: 'bogus' }")]
    [DataRow("{ mode: 'navigate' }")]
    [DataRow("{ credentials: 'all' }")]
    [DataRow("{ redirect: 'never' }")]
    [DataRow("{ method: 'TRACE' }")]
    [DataRow("{ method: 'a b' }")]
    [DataRow("{ cache: 'only-if-cached' }")]
    [DataRow("{ body: 'x' }")]
    [DataRow("{ method: 'PUT', mode: 'no-cors' }")]
    [DataRow("{ signal: {} }")]
    [DataRow("{ window: {} }")]
    [DataRow("{ method: 'POST', body: new ReadableStream() }")]
    public void The_request_constructor_rejects_invalid_init(string init)
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run($$"""
            try { new Request('/x', {{init}}); log('created'); } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal("TypeError");
    }

    [SpecFact]
    [Spec(Fetch, RequestUrl, RequestSection)]
    public void A_url_with_credentials_is_rejected()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            try { new Request('http://user:pass@127.0.0.1:1/'); log('created'); } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal("TypeError");
    }

    [SpecFact]
    [Spec(Fetch, RequestUrl, RequestSection)]
    public void Only_the_standard_methods_are_upper_cased()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            log(new Request('/', { method: 'post' }).method + ',' + new Request('/', { method: 'patch' }).method);
            """);

        page.Log.Should().Equal("POST,patch");
    }

    [SpecFact]
    [Spec(Fetch, "https://fetch.spec.whatwg.org/#headers-class", "Headers class")]
    public void Request_and_response_guards_drop_forbidden_headers_and_immutable_throws()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var r = new Request('/', { headers: { Cookie: 'a=1', 'X-A': '1' } });
            var n = new Request('/', { mode: 'no-cors', headers: { 'X-A': '1', Accept: 'text/html' } });
            var s = new Response('', { headers: { 'Set-Cookie': 'a=1', 'X-B': '2' } });
            var e = Response.error();
            var thrown;
            try { e.headers.set('X-C', '3'); thrown = 'none'; } catch (err) { thrown = err.name; }
            log([r.headers.has('cookie'), r.headers.get('x-a'), n.headers.has('x-a'), n.headers.get('accept'),
                s.headers.has('set-cookie'), s.headers.get('x-b'), thrown].join(','));
            """);

        page.Log.Should().Equal("false,1,false,text/html,false,2,TypeError");
    }

    [SpecFact]
    [Spec(Fetch, RequestUrl, RequestSection)]
    public void A_request_signal_follows_the_init_signal()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var c = new AbortController();
            var r = new Request('/', { signal: c.signal });
            var copy = new Request(r);
            var before = r.signal.aborted;
            c.abort('why');
            log([before, r.signal.aborted, r.signal.reason, copy.signal.reason, r.signal !== c.signal].join(','));
            """);

        page.Log.Should().Equal("false,true,why,why,true");
    }

    [SpecFact]
    [Spec(Fetch, RequestUrl, RequestSection)]
    public async Task A_new_request_takes_the_body_of_its_input()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var input = new Request('/', { method: 'POST', body: 'payload' });
            var copy = new Request(input);
            var reused;
            try { new Request(input); reused = 'created'; } catch (e) { reused = e.name; }
            copy.text().then(function (t) { log([input.bodyUsed, reused, t].join(',')); });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("true,TypeError,payload");
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public async Task A_body_is_a_readable_byte_stream()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var r = new Response('hi');
            var reader = r.body.getReader({ mode: 'byob' });
            reader.read(new Uint8Array(8)).then(function (result) {
                var used = r.bodyUsed;
                return r.text().then(function () { log('read twice'); }, function (e) {
                    log([Array.from(result.value).join(' '), used, r.body === r.body, e.name].join(','));
                });
            });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("104 105,true,true,TypeError");
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public async Task A_readable_stream_is_a_body_with_duplex_half()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var stream = new ReadableStream({ start: function (c) {
                c.enqueue(new TextEncoder().encode('a')); c.enqueue(new TextEncoder().encode('b')); c.close();
            } });
            var r = new Request('/', { method: 'POST', body: stream, duplex: 'half' });
            var locked;
            try { new Request('/', { method: 'POST', body: stream, duplex: 'half' }); locked = 'created'; } catch (e) { locked = e.name; }
            log((r.body === stream) + ',' + locked);
            r.text().then(function (t) { log(t); });
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("true,created", "ab");
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public async Task A_chunk_that_is_not_a_Uint8Array_rejects_the_read()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var stream = new ReadableStream({ start: function (c) { c.enqueue('text'); c.close(); } });
            new Response(stream).text().then(function () { log('read'); }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("TypeError");
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public async Task Reading_many_queued_chunks_does_not_recurse()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var one = new Uint8Array([120]);
            var stream = new ReadableStream({ start: function (c) {
                for (var i = 0; i < 100000; i++) { c.enqueue(one); }
                c.close();
            } });
            new Response(stream).bytes().then(function (b) { log(b.length); }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1, timeoutMs: 60_000);

        page.Log.Should().Equal("100000");
    }

    [SpecFact]
    [Spec(Fetch, RequestUrl, RequestSection)]
    public async Task A_long_chain_of_new_requests_reads_without_recursion()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var stream = new ReadableStream({ start: function (c) { c.enqueue(new Uint8Array([111, 107])); c.close(); } });
            var r = new Request('/', { method: 'POST', body: stream, duplex: 'half' });
            for (var i = 0; i < 100000; i++) { r = new Request(r); }
            r.text().then(function (t) { log(t); }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1, timeoutMs: 60_000);

        page.Log.Should().Equal("ok");
    }

    [SpecFact]
    [Spec(Fetch, ResponseUrl, ResponseSection)]
    public async Task A_long_chain_of_clones_of_a_byte_body_reads_without_recursion()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var r = new Response('ok');
            var first = r.body;
            for (var i = 0; i < 100000; i++) { r = r.clone(); }
            r.text().then(function (t) { log(t); }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1, timeoutMs: 60_000);

        page.Log.Should().Equal("ok");
    }

    [SpecFact]
    [Spec(Fetch, ResponseUrl, ResponseSection)]
    public async Task A_long_chain_of_clones_of_a_stream_body_reads_without_recursion()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var stream = new ReadableStream({ type: 'bytes', start: function (c) { c.enqueue(new Uint8Array([111, 107])); c.close(); } });
            var r = new Response(stream);
            for (var i = 0; i < 100000; i++) { r = r.clone(); }
            r.text().then(function (t) { log(t); }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1, timeoutMs: 60_000);

        page.Log.Should().Equal("ok");
    }

    [SpecFact]
    [Spec(Fetch, ResponseUrl, ResponseSection)]
    public async Task A_clone_reads_the_same_bytes_as_the_original()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var r = new Response('same', { status: 201, statusText: 'Made', headers: { 'X-A': '1' } });
            var c = r.clone();
            Promise.all([r.text(), c.text()]).then(function (t) {
                log([t[0], t[1], c.status, c.statusText, c.headers.get('x-a')].join(','));
            });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("same,same,201,Made,1");
    }

    [SpecFact]
    [Spec(Fetch, ResponseUrl, ResponseSection)]
    public async Task The_static_response_constructors_follow_the_standard()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/dir/");
        page.Run("""
            var e = Response.error();
            var r = Response.redirect('next', 301);
            var bad;
            try { Response.redirect('next', 200); bad = 'created'; } catch (err) { bad = err.name; }
            var j = Response.json({ a: 1 }, { status: 202 });
            var none;
            try { Response.json(undefined); none = 'created'; } catch (err) { none = err.name; }
            log([e.type, e.status, e.body, r.status, r.headers.get('location'), bad, j.status, j.headers.get('content-type'), none].join(','));
            j.json().then(function (v) { log(v.a); });
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("error,0,,301,http://127.0.0.1:1/dir/next,RangeError,202,application/json,TypeError", "1");
    }

    [SpecFact]
    [Spec(Fetch, ResponseUrl, ResponseSection)]
    [DataRow("'x', { status: 100 }", "RangeError")]
    [DataRow("'x', { status: 600 }", "RangeError")]
    [DataRow("'x', { status: 204 }", "TypeError")]
    [DataRow("'x', { statusText: 'bad\\n' }", "TypeError")]
    [DataRow("null, { status: 204 }", "created")]
    public void The_response_constructor_validates_its_init(string args, string expected)
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run($$"""
            try { new Response({{args}}); log('created'); } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal(expected);
    }

    [SpecFact]
    [Spec(Fetch, BodyUrl, BodySection)]
    public async Task Bytes_and_blob_read_the_body_with_its_type()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            new Response('ab').bytes().then(function (b) {
                return new Response(new Blob(['x'], { type: 'text/x' })).blob().then(function (blob) {
                    log([b instanceof Uint8Array, Array.from(b).join(' '), blob.type, new Response('s').headers.get('content-type').replace(';', '|')].join(','));
                });
            });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("true,97 98,text/x,text/plain|charset=UTF-8");
    }

    [SpecFact]
    [Spec(Fetch, "https://fetch.spec.whatwg.org/#fetch-method", "fetch() method")]
    public async Task Fetch_rejects_an_upload_stream_because_Starling_cannot_send_one()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            fetch('/', { method: 'POST', body: new ReadableStream(), duplex: 'half' })
                .then(function () { log('sent'); }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("TypeError");
    }
}
