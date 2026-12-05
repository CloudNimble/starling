// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>In-flight, pending-request and cancellation paths of the streams.</summary>
[TestClass]
public sealed class StreamEdgeCaseTests
{
    private const string ByteUrl = "https://streams.spec.whatwg.org/#rbs-controller-class";
    private const string ByteSection = "4.7 The ReadableByteStreamController class";
    private const string ByobUrl = "https://streams.spec.whatwg.org/#byob-reader-class";
    private const string ByobSection = "4.5 The ReadableStreamBYOBReader class";
    private const string WritableUrl = "https://streams.spec.whatwg.org/#ws-class";
    private const string WritableSection = "5.2 The WritableStream class";
    private const string TransformUrl = "https://streams.spec.whatwg.org/#ts-class";
    private const string TransformSection = "6.2 The TransformStream class";
    private const string TeeUrl = "https://streams.spec.whatwg.org/#readable-stream-tee";
    private const string TeeSection = "4.9.1 Working with readable streams";

    [SpecFact]
    [Spec("streams", ByteUrl, ByteSection)]
    public void Byob_request_is_null_without_a_pending_read_and_stale_after_respond()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            let atStart, stale, afterRespond, reuse;
            const rs = new ReadableStream({
              type: 'bytes',
              start(c) { atStart = c.byobRequest; },
              pull(c) {
                stale = c.byobRequest;
                stale.view[0] = 1;
                stale.respond(1);
                afterRespond = c.byobRequest;
                reuse = thrown(() => stale.respond(1)) + ' ' + stale.view;
              },
            });
            rs.getReader({ mode: 'byob' }).read(new Uint8Array(2)).then(r =>
              log([String(atStart), String(afterRespond), reuse, r.value[0]].join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("null,null,TypeError null,1");
    }

    [SpecFact]
    [Spec("streams", ByobUrl, ByobSection)]
    public void Byob_read_with_min_waits_for_enough_bytes_across_enqueues()
    {
        using var page = new SessionPage();
        page.Run("""
            let controller;
            const rs = new ReadableStream({ type: 'bytes', start(c) { controller = c; } });
            const reader = rs.getReader({ mode: 'byob' });
            let settled = false;
            const read = reader.read(new Uint8Array(4), { min: 3 }).then(r => { settled = true; return r; });
            controller.enqueue(new Uint8Array([1, 2]));
            setTimeout(() => {
              const early = settled;
              controller.enqueue(new Uint8Array([3, 4, 5]));
              read.then(r => reader.read(new Uint8Array(4)).then(next =>
                log([early, r.value.join(''), next.value.join('')].join(','))));
            }, 0);
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("false,1234,5");
    }

    [SpecFact]
    [Spec("streams", ByteUrl, ByteSection)]
    public void Respond_with_new_view_fills_the_read_from_a_transferred_buffer()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            let bad;
            const rs = new ReadableStream({
              type: 'bytes',
              pull(c) {
                const view = c.byobRequest.view;
                bad = thrown(() => c.byobRequest.respondWithNewView(new Uint8Array(2)));
                const filled = new Uint8Array(view.buffer, view.byteOffset, 2);
                filled.set([6, 7]);
                c.byobRequest.respondWithNewView(filled);
              },
            });
            rs.getReader({ mode: 'byob' }).read(new Uint8Array(3)).then(r =>
              log([bad, r.value.join(''), r.value.buffer.byteLength].join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("RangeError,67,3");
    }

    [SpecFact]
    [Spec("streams", ByteUrl, ByteSection)]
    public void Closing_with_a_partial_element_errors_the_stream()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            let controller;
            const rs = new ReadableStream({ type: 'bytes', start(c) { controller = c; } });
            const reader = rs.getReader({ mode: 'byob' });
            const read = reader.read(new Uint16Array(2));
            controller.enqueue(new Uint8Array([1]));
            const closeResult = thrown(() => controller.close());
            Promise.allSettled([read, reader.closed]).then(r =>
              log([closeResult].concat(r.map(x => x.status + ':' + x.reason.constructor.name)).join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("TypeError,rejected:TypeError,rejected:TypeError");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("streams", ByobUrl, ByobSection)]
    public void Cancel_and_release_settle_a_pending_byob_read()
    {
        using var page = new SessionPage();
        page.Run("""
            let reason;
            const canceled = new ReadableStream({ type: 'bytes', cancel(r) { reason = r; } });
            const reader = canceled.getReader({ mode: 'byob' });
            const pendingCancel = reader.read(new Uint8Array(2));
            reader.cancel('stop');
            const released = new ReadableStream({ type: 'bytes' });
            const other = released.getReader({ mode: 'byob' });
            const pendingRelease = other.read(new Uint8Array(2));
            other.releaseLock();
            Promise.allSettled([pendingCancel, pendingRelease]).then(([a, b]) => log([
              a.status, a.value.done, a.value.value, reason,
              b.status, b.reason.constructor.name, released.locked].join(','))).catch(e => log('error ' + e));
            """);
        page.PumpUntilIdle();

        // ReadableStreamCancel runs a pending read-into request's close steps with undefined.
        page.Log.Should().Equal("fulfilled,true,,stop,rejected,TypeError,false");
    }

    [SpecFact]
    [Spec("streams", WritableUrl, WritableSection)]
    public void Abort_during_an_in_flight_write_waits_for_it_then_calls_the_sink()
    {
        using var page = new SessionPage();
        page.Run("""
            const order = [];
            let finishWrite;
            const ws = new WritableStream({
              write(c) { order.push('write ' + c); return new Promise(r => { finishWrite = r; }); },
              abort(r) { order.push('abort ' + r); },
            });
            const writer = ws.getWriter();
            setTimeout(() => {
              const first = writer.write('a');
              const queued = writer.write('b');
              const aborting = writer.abort('stop').then(() => order.push('abort resolved'));
              order.push('abort called');
              setTimeout(() => {
                order.push('finishing');
                finishWrite();
                Promise.allSettled([first, queued, aborting]).then(r => {
                  order.push(r.map(x => x.status).join('+'));
                  log(order.join(','));
                });
              }, 0);
            }, 0);
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("write a,abort called,finishing,abort stop,abort resolved,fulfilled+rejected+fulfilled");
    }

    [SpecFact]
    [Spec("streams", WritableUrl, WritableSection)]
    public void Close_waits_for_queued_writes_and_release_rejects_the_writer_promises()
    {
        using var page = new SessionPage();
        page.Run("""
            const order = [];
            const ws = new WritableStream({
              write(c) { order.push('write ' + c); return new Promise(r => setTimeout(r, 0)); },
              close() { order.push('close'); },
            });
            const writer = ws.getWriter();
            writer.write('a');
            const pending = writer.write('b');
            writer.releaseLock();
            const closed = writer.closed;
            const next = ws.getWriter();
            next.close().then(() => {
              Promise.allSettled([pending, closed]).then(r => {
                order.push(r.map(x => x.status).join('+'));
                log(order.join(','));
              });
            });
            """);
        page.PumpUntilIdle();

        // Releasing the writer does not drop its queued writes.
        page.Log.Should().Equal("write a,write b,close,fulfilled+rejected");
    }

    [SpecFact]
    [Spec("streams", TransformUrl, TransformSection)]
    public void Cancel_and_abort_reach_the_transformer_cancel()
    {
        using var page = new SessionPage();
        page.Run("""
            const reasons = [];
            const make = () => new TransformStream({ cancel(r) { reasons.push(r); } });
            const a = make();
            const b = make();
            Promise.all([a.readable.cancel('from readable'), b.writable.abort('from writable')]).then(() =>
              log(reasons.join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("from readable,from writable");
    }

    [SpecFact]
    [Spec("streams", TransformUrl, TransformSection)]
    public void Transform_waits_for_the_readable_to_be_read()
    {
        using var page = new SessionPage();
        page.Run("""
            const seen = [];
            const ts = new TransformStream({ transform(c, ctl) { seen.push(c); ctl.enqueue(c); } });
            const writer = ts.writable.getWriter();
            writer.write('a');
            writer.write('b');
            setTimeout(() => {
              const before = seen.join('+');
              const reader = ts.readable.getReader();
              reader.read().then(() => setTimeout(() => log('[' + before + '] then ' + seen.join('+')), 0));
            }, 0);
            """);
        page.PumpUntilIdle();

        // The readable side has a high-water mark of 0, so each transform waits for a read.
        page.Log.Should().Equal("[] then a");
    }

    [SpecFact]
    [Spec("streams", TeeUrl, TeeSection)]
    public void Tee_errors_both_branches_and_one_cancel_leaves_the_source_running()
    {
        using var page = new SessionPage();
        page.Run("""
            let controller;
            let canceled = false;
            const rs = new ReadableStream({ start(c) { controller = c; }, cancel() { canceled = true; } });
            const [a, b] = rs.tee();
            a.cancel('one');
            const reader = b.getReader();
            controller.enqueue('x');
            reader.read().then(r => {
              const err = new Error('e');
              controller.error(err);
              return Promise.allSettled([reader.closed]).then(([c]) =>
                log([r.value, canceled, c.status, c.reason === err].join(',')));
            });
            const [c1, c2] = new ReadableStream({ start(c) { c.error(new SyntaxError('s')); } }).tee();
            Promise.allSettled([c1.getReader().closed, c2.getReader().closed]).then(r =>
              log(r.map(x => x.reason.constructor.name).join('+')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("SyntaxError+SyntaxError", "x,false,rejected,true");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("streams", WritableUrl, WritableSection)]
    public void A_window_without_fetch_still_aborts_writable_streams()
    {
        var document = new Document();
        document.AppendChild(document.CreateElement("html"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, document, Js.Hosting.WindowState.Create("https://example.test/"), new WindowInstallOptions());
        FetchTests.Eval(runtime, """
            globalThis.result = 'pending';
            const ws = new WritableStream({ abort(r) { globalThis.result = 'sink ' + r; } });
            ws.abort('stop');
            """);

        runtime.GetGlobal("result").AsString.Should().Be("sink stop");
    }
    [SpecFact]
    [Spec("streams", TeeUrl, TeeSection)]
    [DataRow("default")]
    [DataRow("bytes")]
    public void A_long_chain_of_tees_reads_without_recursion(string kind)
    {
        using var page = new SessionPage();
        page.Run($$"""
            const type = '{{kind}}' === 'bytes' ? 'bytes' : undefined;
            let s = new ReadableStream({ type, start(c) { c.enqueue(new Uint8Array([1, 2])); c.close(); } });
            for (let i = 0; i < 100000; i++) { s = s.tee()[0]; }
            s.getReader().read().then(r => log(Array.from(r.value).join(' ')), e => log(e.name));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("1 2");
    }
    [SpecFact]
    [Spec("streams", TeeUrl, TeeSection)]
    [DataRow("default")]
    [DataRow("bytes")]
    public void Canceling_the_end_of_a_long_tee_chain_reaches_the_source(string kind)
    {
        using var page = new SessionPage();
        page.Run($$"""
            const type = '{{kind}}' === 'bytes' ? 'bytes' : undefined;
            let s = new ReadableStream({ type, cancel(reason) { log('source ' + Array.isArray(reason[0]) + ' ' + reason[1]); } });
            for (let i = 0; i < 100000; i++) { const t = s.tee(); t[1].cancel('other'); s = t[0]; }
            s.cancel('end').then(() => log('canceled'), e => log(e.name));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("source true other", "canceled");
    }
}
