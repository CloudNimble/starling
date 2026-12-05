// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>WritableStream with its default writer and controller.</summary>
[TestClass]
public sealed class WritableStreamTests
{
    private const string ClassUrl = "https://streams.spec.whatwg.org/#ws-class";
    private const string ClassSection = "5.2 The WritableStream class";
    private const string WriterUrl = "https://streams.spec.whatwg.org/#default-writer-class";
    private const string WriterSection = "5.3 The WritableStreamDefaultWriter class";
    private const string ControllerUrl = "https://streams.spec.whatwg.org/#ws-default-controller-class";
    private const string ControllerSection = "5.4 The WritableStreamDefaultController class";

    [SpecFact]
    [Spec("streams", WriterUrl, WriterSection)]
    public void Writes_reach_the_sink_in_order_then_close_runs()
    {
        using var page = new SessionPage();
        page.Run("""
            const seen = [];
            const ws = new WritableStream({
              start() { seen.push('start'); },
              write(chunk, c) { seen.push('write ' + chunk); return new Promise(r => setTimeout(r, 0)); },
              close() { seen.push('close'); },
            });
            const writer = ws.getWriter();
            const w1 = writer.write('a');
            const w2 = writer.write('b');
            const closing = writer.close();
            Promise.all([w1, w2, closing, writer.closed]).then(v => {
              seen.push('done ' + v.every(x => x === undefined));
              log(seen.join(','));
            });
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("start,write a,write b,close,done true");
    }

    [SpecFact]
    [Spec("streams", WriterUrl, WriterSection)]
    public void Desired_size_and_ready_track_backpressure()
    {
        using var page = new SessionPage();
        page.Run("""
            let release;
            const ws = new WritableStream({
              write() { return new Promise(r => { release = r; }); },
            }, { highWaterMark: 2 });
            const writer = ws.getWriter();
            const sizes = [writer.desiredSize];
            let readyCount = 0;
            writer.write('a');
            writer.write('b');
            sizes.push(writer.desiredSize);
            const blocked = writer.ready;
            blocked.then(() => {
              log(sizes.join(',') + ' ready ' + writer.desiredSize);
            });
            setTimeout(() => { release(); setTimeout(() => release(), 0); }, 0);
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("2,0 ready 1");
    }

    [SpecFact]
    [Spec("streams", ClassUrl, ClassSection)]
    public void Abort_rejects_pending_writes_signals_the_controller_and_calls_the_sink()
    {
        using var page = new SessionPage();
        page.Run("""
            let signal;
            let abortReason;
            const ws = new WritableStream({
              start(c) { signal = c.signal; },
              write() { return new Promise(() => {}); },
              abort(r) { abortReason = r; },
            });
            const writer = ws.getWriter();
            const first = writer.write('a');
            const second = writer.write('b');
            let eventReason;
            signal.addEventListener('abort', () => { eventReason = signal.reason; });
            const aborting = writer.abort('stop');
            log('aborted ' + signal.aborted + ' ' + eventReason);
            Promise.allSettled([first, second, writer.closed, writer.write('c'), aborting]).then(r => {
              log(r.map(x => x.status + ':' + x.reason).join(',') + ' sink ' + abortReason);
            });
            """);
        page.PumpUntilIdle();

        // Start has not settled, so no write is in flight and both queued writes reject.
        page.Log.Should().Equal("aborted true stop", "rejected:stop,rejected:stop,rejected:stop,rejected:stop,fulfilled:undefined sink stop");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("streams", ClassUrl, ClassSection)]
    public void Abort_before_writes_calls_the_sink_abort_with_the_reason()
    {
        using var page = new SessionPage();
        page.Run("""
            let abortReason;
            const ws = new WritableStream({ abort(r) { abortReason = r; } });
            const reason = new Error('x');
            ws.abort(reason).then(v => log([v, abortReason === reason, ws.locked].join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal(",true,false");
    }

    [SpecFact]
    [Spec("streams", ControllerUrl, ControllerSection)]
    public void Controller_error_errors_the_stream_and_a_throwing_sink_rejects_the_write()
    {
        using var page = new SessionPage();
        page.Run("""
            const boom = new TypeError('sink');
            const ws = new WritableStream({ write() { throw boom; } });
            const writer = ws.getWriter();
            Promise.allSettled([writer.write('a'), writer.closed, writer.close()]).then(r =>
              log(r.map(x => x.status + ':' + (x.reason === boom)).join(',')));
            let controller;
            const other = new WritableStream({ start(c) { controller = c; } });
            controller.error(new RangeError('c'));
            other.getWriter().closed.catch(e => log('closed ' + e.constructor.name));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("closed RangeError", "rejected:true,rejected:true,rejected:true");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("streams", ClassUrl, ClassSection)]
    public void Locking_and_constructor_validation_follow_the_standard()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            const ws = new WritableStream();
            const writer = ws.getWriter();
            const results = [
              ws.locked,
              thrown(() => ws.getWriter()),
              thrown(() => new WritableStream({ type: 'bytes' })),
              thrown(() => new WritableStream({ write: 1 })),
              thrown(() => new WritableStreamDefaultController()),
            ];
            writer.releaseLock();
            results.push(ws.locked, thrown(() => writer.desiredSize));
            Promise.allSettled([writer.closed, writer.write('x'), ws.close(), ws.close()]).then(r =>
              log(results.concat(r.map(x => x.status + ':' + (x.reason ? x.reason.constructor.name : ''))).join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal(
            "true,TypeError,RangeError,TypeError,TypeError,false,TypeError,rejected:TypeError,rejected:TypeError,fulfilled:,rejected:TypeError");
    }
}
