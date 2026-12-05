// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>pipeTo, pipeThrough, TransformStream and the queuing strategies.</summary>
[TestClass]
public sealed class PipeAndTransformStreamTests
{
    private const string PipeUrl = "https://streams.spec.whatwg.org/#rs-pipeTo";
    private const string PipeSection = "4.2.4 Constructor, methods, and properties";
    private const string TransformUrl = "https://streams.spec.whatwg.org/#ts-class";
    private const string TransformSection = "6.2 The TransformStream class";
    private const string StrategyUrl = "https://streams.spec.whatwg.org/#qs";
    private const string StrategySection = "7 Queuing strategies";

    [SpecFact]
    [Spec("streams", PipeUrl, PipeSection)]
    public void Pipe_moves_every_chunk_and_closes_the_destination()
    {
        using var page = new SessionPage();
        page.Run("""
            const sink = [];
            let closed = false;
            const rs = new ReadableStream({ start(c) { c.enqueue(1); c.enqueue(2); c.enqueue(3); c.close(); } });
            const ws = new WritableStream({ write(c) { sink.push(c); }, close() { closed = true; } });
            const p = rs.pipeTo(ws);
            log('locked ' + rs.locked + ' ' + ws.locked);
            p.then(v => log([v, sink.join('+'), closed, rs.locked, ws.locked].join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("locked true true", ",1+2+3,true,false,false");
    }

    [SpecFact]
    [Spec("streams", PipeUrl, PipeSection)]
    public void Pipe_propagates_errors_both_ways_unless_prevented()
    {
        using var page = new SessionPage();
        page.Run("""
            const err = new Error('source');
            let abortReason, cancelReason;
            const forward = new ReadableStream({ start(c) { c.error(err); } })
              .pipeTo(new WritableStream({ abort(r) { abortReason = r; } }));
            const kept = new WritableStream();
            const forwardPrevented = new ReadableStream({ start(c) { c.error(err); } }).pipeTo(kept, { preventAbort: true });
            const destErr = new Error('dest');
            const backward = new ReadableStream({ cancel(r) { cancelReason = r; } })
              .pipeTo(new WritableStream({ start(c) { c.error(destErr); } }));
            Promise.allSettled([forward, forwardPrevented, backward]).then(r => {
              log(r.map(x => x.status).join(','));
              log([r[0].reason === err, abortReason === err, r[1].reason === err, kept.locked,
                   r[2].reason === destErr, cancelReason === destErr].join(','));
              const w = kept.getWriter();
              w.write('still').then(() => log('kept writable'));
            });
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("rejected,rejected,rejected", "true,true,true,false,true,true", "kept writable");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("streams", PipeUrl, PipeSection)]
    public void Prevent_close_leaves_the_destination_open()
    {
        using var page = new SessionPage();
        page.Run("""
            const sink = [];
            const ws = new WritableStream({ write(c) { sink.push(c); } });
            ReadableStream.from(['a']).pipeTo(ws, { preventClose: true }).then(() => {
              const w = ws.getWriter();
              return w.write('b').then(() => log(sink.join(',')));
            });
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("a,b");
    }

    [SpecFact]
    [Spec("streams", PipeUrl, PipeSection)]
    public void An_abort_signal_stops_the_pipe_and_cancels_both_ends()
    {
        using var page = new SessionPage();
        page.Run("""
            let cancelReason, abortReason;
            const controller = new AbortController();
            const rs = new ReadableStream({ pull(c) { c.enqueue('x'); }, cancel(r) { cancelReason = r; } });
            const ws = new WritableStream({ write() { return new Promise(r => setTimeout(r, 0)); }, abort(r) { abortReason = r; } });
            const p = rs.pipeTo(ws, { signal: controller.signal });
            setTimeout(() => controller.abort(), 0);
            p.catch(e => log([e.name, e === cancelReason, e === abortReason].join(',')));
            const pre = new AbortController();
            pre.abort('early');
            new ReadableStream().pipeTo(new WritableStream(), { signal: pre.signal, preventCancel: true })
              .catch(e => log('pre ' + e));
            new ReadableStream().pipeTo(new WritableStream(), { signal: {} }).catch(e => log('bad ' + e.constructor.name));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("bad TypeError", "pre early", "AbortError,true,true");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("streams", PipeUrl, PipeSection)]
    public void Pipe_through_returns_the_readable_side_and_checks_locks()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            const ts = new TransformStream();
            const rs = new ReadableStream();
            const out = rs.pipeThrough(ts);
            const locked = new ReadableStream();
            locked.getReader();
            log([out === ts.readable, rs.locked, ts.writable.locked,
                 thrown(() => locked.pipeThrough(new TransformStream())),
                 thrown(() => new ReadableStream().pipeThrough({ readable: new ReadableStream() })),
                 thrown(() => new ReadableStream().pipeThrough(ts))].join(','));
            """);

        page.Log.Should().Equal("true,true,true,TypeError,TypeError,TypeError");
    }

    [SpecFact]
    [Spec("streams", TransformUrl, TransformSection)]
    public void Transform_stream_runs_transform_and_flush_with_backpressure()
    {
        using var page = new SessionPage();
        page.Run("""
            const calls = [];
            const ts = new TransformStream({
              start(c) { calls.push('start ' + c.desiredSize); },
              transform(chunk, c) { calls.push('transform ' + chunk); c.enqueue(chunk * 2); c.enqueue(chunk * 3); },
              flush(c) { calls.push('flush'); c.enqueue('end'); },
            });
            const writer = ts.writable.getWriter();
            const before = writer.desiredSize;
            writer.write(1);
            writer.close();
            (async () => {
              const out = [];
              for await (const c of ts.readable) { out.push(c); }
              log([before, calls.join('|'), out.join('+')].join(','));
            })();
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("1,start 0|transform 1|flush,2+3+end");
    }

    [SpecFact]
    [Spec("streams", TransformUrl, TransformSection)]
    public void Terminate_closes_the_readable_and_errors_the_writable()
    {
        using var page = new SessionPage();
        page.Run("""
            const ts = new TransformStream({ start(c) { c.enqueue('only'); c.terminate(); } });
            const reader = ts.readable.getReader();
            Promise.all([reader.read(), reader.read(), ts.writable.getWriter().closed.catch(e => e.constructor.name)])
              .then(([a, b, c]) => log([a.value, b.done, c].join(',')));
            const failing = new TransformStream({ transform() { throw new SyntaxError('t'); } });
            const w = failing.writable.getWriter();
            Promise.allSettled([w.write('x'), failing.readable.getReader().read()]).then(r =>
              log(r.map(x => x.status + ':' + x.reason.constructor.name).join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("only,true,TypeError", "rejected:SyntaxError,rejected:SyntaxError");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("streams", StrategyUrl, StrategySection)]
    public void Queuing_strategies_report_high_water_mark_and_size()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            const b = new ByteLengthQueuingStrategy({ highWaterMark: 16 });
            const c = new CountQueuingStrategy({ highWaterMark: '4' });
            log([b.highWaterMark, c.highWaterMark, b.size(new Uint8Array(5)), c.size('anything'),
                 b.size === new ByteLengthQueuingStrategy({ highWaterMark: 1 }).size,
                 b.size.name, b.size.length, c.size.length,
                 thrown(() => new CountQueuingStrategy({})),
                 thrown(() => new CountQueuingStrategy()),
                 thrown(() => new b.size()),
                 thrown(() => b.size())].join(','));
            let controller;
            new ReadableStream({ start(ctl) { controller = ctl; } }, b);
            controller.enqueue(new Uint8Array(10));
            log('desired ' + controller.desiredSize);
            """);

        page.Log.Should().Equal("16,4,5,1,true,size,1,0,TypeError,TypeError,TypeError,TypeError", "desired 6");
    }
}
