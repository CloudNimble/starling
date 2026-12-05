// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// ReadableStream with its default reader and controller, tee, async iteration
/// and <c>ReadableStream.from</c>.
/// </summary>
[TestClass]
public sealed class ReadableStreamTests
{
    private const string ClassUrl = "https://streams.spec.whatwg.org/#rs-class";
    private const string ClassSection = "4.2 The ReadableStream class";
    private const string ReaderUrl = "https://streams.spec.whatwg.org/#default-reader-class";
    private const string ReaderSection = "4.4 The ReadableStreamDefaultReader class";
    private const string ControllerUrl = "https://streams.spec.whatwg.org/#rs-default-controller-class";
    private const string ControllerSection = "4.6 The ReadableStreamDefaultController class";
    private const string TeeUrl = "https://streams.spec.whatwg.org/#readable-stream-tee";
    private const string TeeSection = "4.9.1 Working with readable streams";
    private const string IterationUrl = "https://streams.spec.whatwg.org/#rs-asynciterator";
    private const string IterationSection = "4.2.5 Asynchronous iteration";
    private const string FromUrl = "https://streams.spec.whatwg.org/#rs-from";

    [SpecFact]
    [Spec("streams", ClassUrl, ClassSection)]
    public void Interfaces_follow_web_idl_shape()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            log([
              Object.prototype.toString.call(new ReadableStream()),
              Object.prototype.toString.call(new ReadableStream().getReader()),
              ReadableStream.length, ReadableStream.from.length, ReadableStreamDefaultReader.length,
              thrown(() => ReadableStream()),
              thrown(() => new ReadableStreamDefaultController()),
              thrown(() => new ReadableByteStreamController()),
              thrown(() => new ReadableStreamBYOBRequest()),
              ReadableStream.prototype[Symbol.asyncIterator] === ReadableStream.prototype.values,
              Object.getPrototypeOf(Object.getPrototypeOf(new ReadableStream().values()))
                === Object.getPrototypeOf(Object.getPrototypeOf(Object.getPrototypeOf((async function* () {})()))),
              Object.prototype.toString.call(new ReadableStream().values()),
              typeof Object.getOwnPropertyDescriptor(ReadableStream.prototype, 'locked').get,
            ].join('|'));
            """);

        page.Log.Should().Equal(
            "[object ReadableStream]|[object ReadableStreamDefaultReader]|0|1|1|TypeError|TypeError|TypeError|TypeError|true|true|[object ReadableStream AsyncIterator]|function");
    }

    [SpecFact]
    [Spec("streams", ClassUrl, "4.2.4 Constructor, methods, and properties")]
    public void Constructor_validates_the_source_and_strategy()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            const order = [];
            new ReadableStream({
              get start() { order.push('start'); return undefined; },
              get pull() { order.push('pull'); return undefined; },
              get cancel() { order.push('cancel'); return undefined; },
              get type() { order.push('type'); return undefined; },
            }, {
              get highWaterMark() { order.push('highWaterMark'); return 1; },
              get size() { order.push('size'); return undefined; },
            });
            log(order.join(','));
            log([
              thrown(() => new ReadableStream(1)),
              thrown(() => new ReadableStream(null)),
              thrown(() => new ReadableStream({ type: 'nope' })),
              thrown(() => new ReadableStream({ start: 1 })),
              thrown(() => new ReadableStream({}, { highWaterMark: -1 })),
              thrown(() => new ReadableStream({}, { highWaterMark: NaN })),
              thrown(() => new ReadableStream({}, { size: 1 })),
              thrown(() => new ReadableStream({ type: 'bytes' }, { size() { return 1; } })),
              thrown(() => new ReadableStream({ start() { throw new SyntaxError('x'); } })),
              thrown(() => new ReadableStream(undefined, { highWaterMark: Infinity })),
            ].join(','));
            """);

        page.Log.Should().Equal(
            "highWaterMark,size,cancel,pull,start,type",
            "TypeError,TypeError,TypeError,TypeError,RangeError,RangeError,TypeError,RangeError,SyntaxError,none");
    }

    [SpecFact]
    [Spec("streams", ControllerUrl, ControllerSection)]
    public void Pull_runs_after_start_settles_and_until_the_queue_is_full()
    {
        using var page = new SessionPage();
        page.Run("""
            let controller;
            let pulls = 0;
            new ReadableStream({
              start(c) { controller = c; log('start ' + c.desiredSize); },
              pull(c) { pulls++; log('pull ' + c.desiredSize); c.enqueue(pulls); },
            }, { highWaterMark: 3 });
            log('constructed');
            Promise.resolve().then(() => log('microtask'));
            setTimeout(() => log('pulls ' + pulls + ' desired ' + controller.desiredSize), 0);
            """);
        page.PumpUntilIdle();

        // The start promise's reaction is queued during the constructor, so the
        // first pull comes before a microtask queued afterwards. Pulling stops
        // once desiredSize reaches 0.
        page.Log.Should().Equal("start 3", "constructed", "pull 3", "microtask", "pull 2", "pull 1", "pulls 3 desired 0");
    }

    [SpecFact]
    [Spec("streams", ControllerUrl, ControllerSection)]
    public void A_size_function_sets_desired_size_and_a_throwing_size_errors_the_stream()
    {
        using var page = new SessionPage();
        page.Run("""
            let controller;
            const rs = new ReadableStream({ start(c) { controller = c; } },
              { highWaterMark: 10, size(chunk) { if (chunk === 'bad') { throw new URIError('size'); } return chunk.length; } });
            controller.enqueue('abcd');
            const desired = controller.desiredSize;
            let thrown;
            try { controller.enqueue('bad'); } catch (e) { thrown = e.constructor.name; }
            rs.getReader().closed.catch(e => log([desired, thrown, e.constructor.name, String(controller.desiredSize)].join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("6,URIError,URIError,null");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("streams", ReaderUrl, ReaderSection)]
    public void Reader_reads_chunks_then_done_and_closed_resolves()
    {
        using var page = new SessionPage();
        page.Run("""
            const rs = new ReadableStream({ start(c) { c.enqueue('a'); c.enqueue('b'); c.close(); } });
            const reader = rs.getReader();
            let closed = 'pending';
            reader.closed.then(v => { closed = 'closed ' + v; });
            (async () => {
              const results = [];
              for (let i = 0; i < 3; i++) {
                const r = await reader.read();
                results.push(r.value + ':' + r.done + ':' + Object.keys(r).join('+'));
              }
              log(results.join(','));
              log(closed + ' locked ' + rs.locked);
              reader.releaseLock();
              log('released ' + rs.locked);
            })();
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("a:false:value+done,b:false:value+done,undefined:true:value+done", "closed undefined locked true", "released false");
    }

    [SpecFact]
    [Spec("streams", ReaderUrl, ReaderSection)]
    public void Releasing_a_reader_rejects_pending_reads_and_closed_with_type_errors()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            const rs = new ReadableStream();
            const reader = rs.getReader();
            const second = thrown(() => rs.getReader());
            const third = thrown(() => new ReadableStreamDefaultReader(rs));
            const pending = reader.read();
            reader.releaseLock();
            Promise.allSettled([pending, reader.closed, reader.read(), reader.cancel()]).then(results => {
              log([second, third].concat(results.map(r => r.status + ':' + r.reason.constructor.name)).join(','));
              log('relock ' + (rs.getReader() instanceof ReadableStreamDefaultReader));
            });
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("TypeError,TypeError,rejected:TypeError,rejected:TypeError,rejected:TypeError,rejected:TypeError", "relock true");
    }

    [SpecFact]
    [Spec("streams", ClassUrl, "4.2.4 Constructor, methods, and properties")]
    public void Cancel_passes_the_reason_to_the_source_and_resolves_with_undefined()
    {
        using var page = new SessionPage();
        page.Run("""
            let reason;
            const rs = new ReadableStream({ start(c) { c.enqueue('x'); }, cancel(r) { reason = r; return 'ignored'; } });
            const locked = new ReadableStream();
            locked.getReader();
            Promise.all([
              rs.cancel('why').then(v => 'resolved ' + v + ' ' + reason),
              locked.cancel().catch(e => 'locked ' + e.constructor.name),
              rs.getReader().read().then(r => 'after ' + r.done),
            ]).then(v => log(v.join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("resolved undefined why,locked TypeError,after true");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-operations", "3.7.4 Operations")]
    public void Promise_members_reject_for_a_bad_receiver_instead_of_throwing()
    {
        using var page = new SessionPage();
        page.Run("""
            const calls = [
              () => ReadableStream.prototype.cancel.call({}),
              () => ReadableStream.prototype.pipeTo.call({}, new WritableStream()),
              () => new ReadableStream().pipeTo({}),
              () => ReadableStreamDefaultReader.prototype.read.call({}),
              () => ReadableStreamDefaultReader.prototype.cancel.call({}),
              () => Object.getOwnPropertyDescriptor(ReadableStreamDefaultReader.prototype, 'closed').get.call({}),
              () => WritableStream.prototype.abort.call({}),
              () => WritableStream.prototype.close.call({}),
              () => WritableStreamDefaultWriter.prototype.write.call({}),
              () => Object.getOwnPropertyDescriptor(WritableStreamDefaultWriter.prototype, 'ready').get.call({}),
              () => ReadableStreamBYOBReader.prototype.read.call({}, new Uint8Array(1)),
            ];
            Promise.allSettled(calls.map(f => f())).then(results =>
              log(results.map(r => r.status + ':' + r.reason.constructor.name).join(',')));
            let syncThrow;
            try { ReadableStream.prototype.getReader.call({}); } catch (e) { syncThrow = e.constructor.name; }
            log('getReader ' + syncThrow);
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("getReader TypeError", string.Join(',', Enumerable.Repeat("rejected:TypeError", 11)));
    }

    [SpecFact]
    [Spec("streams", ControllerUrl, ControllerSection)]
    public void Erroring_a_stream_rejects_reads_without_reporting_an_unhandled_rejection()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            let controller;
            const rs = new ReadableStream({ start(c) { controller = c; } });
            const reader = rs.getReader();
            const read = reader.read();
            const error = new RangeError('boom');
            controller.error(error);
            controller.error(new Error('ignored'));
            const enqueue = thrown(() => controller.enqueue('x'));
            const close = thrown(() => controller.close());
            Promise.allSettled([read, reader.read(), rs.cancel()]).then(r =>
              log([enqueue, close, String(controller.desiredSize)].concat(r.map(x => x.status + ':' + (x.reason === error))).join(',')));
            const silent = new ReadableStream({ start(c) { c.error(new Error('nobody listens')); } });
            silent.getReader();
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("TypeError,TypeError,null,rejected:true,rejected:true,rejected:false");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("streams", TeeUrl, TeeSection)]
    public void Tee_delivers_every_chunk_to_both_branches()
    {
        using var page = new SessionPage();
        page.Run("""
            const chunk = { n: 1 };
            const rs = new ReadableStream({ start(c) { c.enqueue(chunk); c.enqueue('b'); c.close(); } });
            const [left, right] = rs.tee();
            async function all(stream) { const out = []; for await (const c of stream) { out.push(c); } return out; }
            Promise.all([all(left), all(right)]).then(([l, r]) =>
              log([rs.locked, l.length, r.length, l[0] === chunk, r[0] === chunk, l[1], r[1]].join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("true,2,2,true,true,b,b");
    }

    [SpecFact]
    [Spec("streams", TeeUrl, TeeSection)]
    public void Canceling_both_tee_branches_cancels_the_source_with_both_reasons()
    {
        using var page = new SessionPage();
        page.Run("""
            let reason;
            const rs = new ReadableStream({ cancel(r) { reason = r; } });
            const [left, right] = rs.tee();
            const first = left.cancel('one');
            log('after first ' + (reason === undefined));
            Promise.all([first, right.cancel('two')]).then(() =>
              log([Array.isArray(reason), reason.join('+')].join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("after first true", "true,one+two");
    }

    [SpecFact]
    [Spec("streams", TeeUrl, TeeSection)]
    public void Tee_and_pipe_do_not_call_a_patched_then()
    {
        using var page = new SessionPage();
        page.Run("""
            let calls = 0;
            Object.prototype.then = function () { calls++; };
            const [a, b] = new ReadableStream({ start(c) { c.enqueue(1); c.close(); } }).tee();
            const sink = [];
            const piped = a.pipeTo(new WritableStream({ write(c) { sink.push(c); } }));
            b.cancel();
            setTimeout(() => {
              delete Object.prototype.then;
              piped.then(() => log(sink.join(',') + ' calls ' + calls));
            }, 0);
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("1 calls 0");
    }

    [SpecFact]
    [Spec("streams", IterationUrl, IterationSection)]
    public void Breaking_out_of_for_await_cancels_the_stream_unless_prevented()
    {
        using var page = new SessionPage();
        page.Run("""
            let canceled = [];
            function source(name) {
              return new ReadableStream({
                pull(c) { c.enqueue(name); },
                cancel(r) { canceled.push(name + ':' + r); },
              });
            }
            (async () => {
              const first = source('a');
              for await (const c of first) { break; }
              const second = source('b');
              for await (const c of second.values({ preventCancel: true })) { break; }
              const third = source('c');
              const it = third.values();
              const ret = await it.return('stop');
              const after = await it.next();
              log([canceled.join(','), first.locked, second.locked, ret.done, ret.value, after.done].join('|'));
            })();
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("a:undefined,c:stop|false|false|true|stop|true");
    }

    [SpecFact]
    [Spec("streams", IterationUrl, IterationSection)]
    public void Async_iterator_queues_next_calls_and_rejects_on_error()
    {
        using var page = new SessionPage();
        page.Run("""
            let controller;
            const rs = new ReadableStream({ start(c) { controller = c; } });
            const it = rs[Symbol.asyncIterator]();
            const p1 = it.next();
            const p2 = it.next();
            const p3 = it.next();
            controller.enqueue('x');
            controller.error(new EvalError('e'));
            Promise.allSettled([p1, p2, p3, it.next()]).then(r => log(r.map(x =>
              x.status === 'fulfilled' ? x.value.value + ':' + x.value.done : x.reason.constructor.name).join(',')));
            it.next.call({}).catch(e => log('brand ' + e.constructor.name));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("brand TypeError", "x:false,EvalError,undefined:true,undefined:true");
    }

    [SpecFact]
    [Spec("streams", FromUrl, ClassSection)]
    public void From_reads_async_and_sync_iterables_and_closes_the_iterator_on_cancel()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            async function all(stream) { const out = []; for await (const c of stream) { out.push(c); } return out; }
            let returned;
            const iterable = {
              [Symbol.iterator]() {
                let i = 0;
                return { next() { i++; return { value: i, done: i > 5 }; }, return(r) { returned = r; return {}; } };
              }
            };
            (async () => {
              const fromGen = await all(ReadableStream.from((async function* () { yield 'a'; yield 'b'; })()));
              const fromPromises = await all(ReadableStream.from([Promise.resolve('p'), 'q']));
              const rs = ReadableStream.from(iterable);
              const reader = rs.getReader();
              const first = await reader.read();
              await reader.cancel('enough');
              log([fromGen.join('+'), fromPromises.join('+'), first.value, returned,
                   thrown(() => ReadableStream.from(5)), thrown(() => ReadableStream.from(null))].join(','));
            })();
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("a+b,p+q,1,enough,TypeError,TypeError");
    }
}
