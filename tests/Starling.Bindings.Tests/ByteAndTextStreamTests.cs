// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Readable byte streams, the BYOB reader, and the text codec streams.</summary>
[TestClass]
public sealed class ByteAndTextStreamTests
{
    private const string ByteUrl = "https://streams.spec.whatwg.org/#rbs-controller-class";
    private const string ByteSection = "4.7 The ReadableByteStreamController class";
    private const string ByobUrl = "https://streams.spec.whatwg.org/#byob-reader-class";
    private const string ByobSection = "4.5 The ReadableStreamBYOBReader class";
    private const string EncoderUrl = "https://encoding.spec.whatwg.org/#interface-textencoderstream";
    private const string EncoderSection = "7.4 Interface TextEncoderStream";
    private const string DecoderUrl = "https://encoding.spec.whatwg.org/#interface-textdecoderstream";
    private const string DecoderSection = "7.3 Interface TextDecoderStream";

    [SpecFact]
    [Spec("streams", ByobUrl, ByobSection)]
    public void Byob_read_fills_the_given_buffer_and_detaches_the_original()
    {
        using var page = new SessionPage();
        page.Run("""
            const rs = new ReadableStream({
              type: 'bytes',
              start(c) { c.enqueue(new Uint8Array([1, 2, 3, 4, 5])); c.close(); },
            });
            const reader = rs.getReader({ mode: 'byob' });
            const buffer = new ArrayBuffer(3);
            (async () => {
              const first = await reader.read(new Uint8Array(buffer));
              const second = await reader.read(new Uint16Array(4));
              const third = await reader.read(new Uint8Array(1));
              log([buffer.byteLength, first.value.join(''), first.value.buffer !== buffer,
                   second.value.constructor.name, second.value.byteLength,
                   third.done, third.value.byteLength].join(','));
            })().catch(e => log('error ' + e));
            """);
        page.PumpUntilIdle();

        // Two bytes remain for the Uint16Array, which is one element.
        page.Log.Should().Equal("0,123,true,Uint16Array,2,true,0");
    }

    [SpecFact]
    [Spec("streams", ByteUrl, ByteSection)]
    public void Byob_request_lets_the_source_write_into_the_reader_buffer()
    {
        using var page = new SessionPage();
        page.Run("""
            const rs = new ReadableStream({
              type: 'bytes',
              pull(c) {
                const view = c.byobRequest.view;
                view[0] = 7; view[1] = 8;
                c.byobRequest.respond(2);
              },
            });
            const reader = rs.getReader({ mode: 'byob' });
            reader.read(new Uint8Array(4)).then(r => log([r.value.length, r.value[0], r.value[1], r.done].join(',')));
            const auto = new ReadableStream({
              type: 'bytes',
              autoAllocateChunkSize: 8,
              pull(c) { log('auto ' + c.byobRequest.view.byteLength); c.byobRequest.view[0] = 9; c.byobRequest.respond(1); },
            });
            auto.getReader().read().then(r => log('default ' + r.value.constructor.name + ' ' + r.value.length + ' ' + r.value[0]));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("auto 8", "2,7,8,false", "default Uint8Array 1 9");
    }

    [SpecFact]
    [Spec("streams", ByobUrl, ByobSection)]
    public void Byob_read_validates_the_view_and_min()
    {
        using var page = new SessionPage();
        page.Run("""
            function thrown(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            const rs = new ReadableStream({ type: 'bytes' });
            const reader = rs.getReader({ mode: 'byob' });
            const settled = Promise.allSettled([
              reader.read(new Uint8Array(0)),
              reader.read(new Uint8Array(2), { min: 3 }),
              reader.read(new Uint8Array(2), { min: 0 }),
              reader.read({}),
            ]);
            const sync = [
              thrown(() => new ReadableStream().getReader({ mode: 'byob' })),
              thrown(() => new ReadableStream().getReader({ mode: 'other' })),
              thrown(() => new ReadableStream({ type: 'bytes', autoAllocateChunkSize: 0 })),
            ];
            settled.then(r => log(sync.concat(r.map(x => x.status + ':' + x.reason.constructor.name)).join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("TypeError,TypeError,TypeError,rejected:TypeError,rejected:RangeError,rejected:TypeError,rejected:TypeError");
    }

    [SpecFact]
    [Spec("streams", ByteUrl, ByteSection)]
    public void Byte_stream_tee_gives_each_branch_its_own_copy()
    {
        using var page = new SessionPage();
        page.Run("""
            const rs = new ReadableStream({ type: 'bytes', start(c) { c.enqueue(new Uint8Array([4, 5])); c.close(); } });
            const [a, b] = rs.tee();
            Promise.all([a.getReader().read(), b.getReader({ mode: 'byob' }).read(new Uint8Array(4))]).then(([x, y]) =>
              log([x.value.join(''), y.value.join(''), x.value.buffer !== y.value.buffer].join(',')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("45,45,true");
    }

    [SpecFact]
    [Spec("encoding", EncoderUrl, EncoderSection)]
    public void Text_encoder_stream_joins_surrogate_pairs_split_across_chunks()
    {
        using var page = new SessionPage();
        page.Run("""
            async function collect(chunks) {
              const out = [];
              const stream = ReadableStream.from(chunks).pipeThrough(new TextEncoderStream());
              for await (const c of stream) { out.push(c.constructor.name + ':' + Array.from(c).join(' ')); }
              return out.join('|');
            }
            (async () => {
              log(await collect(['\uD83D', '\uDE00']));
              log(await collect(['a', '', '\uD83D']));
              log(await collect(['\uDE00x']));
              log(new TextEncoderStream().encoding);
            })();
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("Uint8Array:240 159 152 128", "Uint8Array:97|Uint8Array:239 191 189", "Uint8Array:239 191 189 120", "utf-8");
    }

    [SpecFact]
    [Spec("encoding", DecoderUrl, DecoderSection)]
    public void Text_decoder_stream_decodes_split_sequences_and_errors_when_fatal()
    {
        using var page = new SessionPage();
        page.Run("""
            async function collect(chunks, label, options) {
              const out = [];
              const stream = ReadableStream.from(chunks).pipeThrough(new TextDecoderStream(label, options));
              for await (const c of stream) { out.push(c); }
              return out.join('|');
            }
            (async () => {
              log(await collect([new Uint8Array([0xE2, 0x82]), new Uint8Array([0xAC])]));
              log(await collect([new Uint8Array([0xE2])]));
              log(await collect([new Uint8Array([0xE9, 0x00]).buffer], 'utf-16le'));
              const d = new TextDecoderStream('utf-16le', { fatal: true, ignoreBOM: true });
              log([d.encoding, d.fatal, d.ignoreBOM].join(','));
              try { await collect([new Uint8Array([0xFF])], 'utf-8', { fatal: true }); } catch (e) { log('fatal ' + e.constructor.name); }
              try { new TextDecoderStream('nope'); } catch (e) { log('label ' + e.constructor.name); }
            })().catch(e => log('error ' + e));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("€", "�", "é", "utf-16le,true,true", "fatal TypeError", "label RangeError");
    }
}
