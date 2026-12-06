// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Bindings.Streams;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;
using Starling.Net.Fetch;

namespace Starling.Bindings;

/// <summary>
/// A body of the Fetch Standard (§2.2.7): a <c>ReadableStream</c> and, when the
/// body came from bytes, those bytes as its source. A body from bytes creates
/// its stream on first use. Members run on the script thread.
/// </summary>
internal sealed class FetchBody
{
    private ReadableStream? _stream;

    // The reader a proxy body pulls from, and whether a later proxy took it over.
    private ReadableStreamDefaultReader? _upstream;
    private bool _upstreamUsed;

    private FetchBody(ReadOnlyMemory<byte>? source, ReadableStream? stream)
    {
        Source = source;
        _stream = stream;
    }

    /// <summary>The bytes a redirect or a clone can send again; null for a
    /// body that is only a stream.</summary>
    public ReadOnlyMemory<byte>? Source { get; }

    public static FetchBody FromBytes(ReadOnlyMemory<byte> bytes) => new(bytes, null);

    public static FetchBody FromStream(ReadableStream stream) => new(null, stream);

    /// <summary>The body's stream, created from <see cref="Source"/> on first use.</summary>
    public ReadableStream Stream(JsRealm realm) => _stream ??= BytesStream(realm, Source!.Value);

    /// <summary>The stream is disturbed: script or a reader read from it.</summary>
    public bool Disturbed => _stream is { Disturbed: true };

    /// <summary>"Unusable": disturbed or locked.</summary>
    public bool Unusable => _stream is { } stream && (stream.Disturbed || stream.Locked);

    /// <summary>"Clone a body". A body from bytes gives the clone its own
    /// stream of the same bytes. Otherwise the stream is teed: this body keeps
    /// one branch and the clone gets the other.</summary>
    public FetchBody Clone(JsRealm realm)
    {
        if (_stream is null || Source is not null)
        {
            return new FetchBody(Source, null);
        }

        var (branch1, branch2) = ReadableStreamOps.ReadableStreamTee(_stream);
        _stream = branch1;
        return new FetchBody(Source, branch2);
    }

    /// <summary>Moves the body to a new <c>Request</c>, as <c>new Request(input)</c>
    /// does: this body's stream becomes locked and disturbed, and the new body
    /// reads what it would have read.</summary>
    public FetchBody Transfer(JsRealm realm)
    {
        var stream = Stream(realm);
        var reader = ReadableStreamOps.AcquireReadableStreamDefaultReader(stream);
        stream.Disturbed = true;
        if (Source is { } source)
        {
            return FromBytes(source);
        }

        // An unread proxy has nothing queued, so the new proxy reads from the
        // same upstream reader. A chain of new Request(r) calls stays one proxy
        // deep instead of nesting one read per call.
        if (_upstream is { } upstream && !_upstreamUsed)
        {
            _upstreamUsed = true;
            reader = upstream;
        }

        ReadableStream? proxy = null;
        proxy = ReadableStreamOps.CreateReadableStream(realm, static () => JsValue.Undefined, () =>
        {
            var controller = (ReadableStreamDefaultController)proxy!.Controller;
            var pulled = StreamPromises.New(realm);
            ReadableStreamOps.ReadableStreamDefaultReaderRead(reader, new ReadRequest(
                chunk =>
                {
                    ReadableStreamOps.ReadableStreamDefaultControllerEnqueue(controller, chunk);
                    StreamPromises.Resolve(realm, pulled, JsValue.Undefined);
                },
                () =>
                {
                    ReadableStreamOps.ReadableStreamDefaultControllerClose(controller);
                    StreamPromises.Resolve(realm, pulled, JsValue.Undefined);
                },
                error =>
                {
                    ReadableStreamOps.ReadableStreamDefaultControllerError(controller, error);
                    StreamPromises.Resolve(realm, pulled, JsValue.Undefined);
                }));
            return pulled;
        }, reason => ReadableStreamOps.ReadableStreamReaderGenericCancel(reader, reason), highWaterMark: 0);
        return new FetchBody(null, proxy) { _upstream = reader };
    }

    /// <summary>Cancels the stream when it is still readable, as aborting a
    /// fetch does to the request body.</summary>
    public void Cancel(JsValue reason)
    {
        if (_stream is { State: ReadableStreamState.Readable } stream && !stream.Locked)
        {
            StreamPromises.MarkAsHandled(ReadableStreamOps.ReadableStreamCancel(stream, reason));
        }
    }

    /// <summary>A byte stream that yields <paramref name="bytes"/> on the first read and closes.</summary>
    private static ReadableStream BytesStream(JsRealm realm, ReadOnlyMemory<byte> bytes)
    {
        ReadableStream? stream = null;
        stream = ReadableStreamOps.CreateReadableByteStream(realm, static () => JsValue.Undefined, () =>
        {
            var controller = (ReadableByteStreamController)stream!.Controller;
            if (!bytes.IsEmpty)
            {
                ReadableStreamOps.ReadableByteStreamControllerEnqueue(controller, TypedArrayCtors.CreateUint8Array(realm, bytes.Span));
            }

            Close(controller);
            return StreamPromises.ResolvedWithUndefined(realm);
        }, _ => StreamPromises.ResolvedWithUndefined(realm));
        return stream;
    }

    /// <summary>"Close" a byte stream on behalf of a source, answering a
    /// pending BYOB read with zero bytes.</summary>
    internal static void Close(ReadableByteStreamController controller)
    {
        ReadableStreamOps.ReadableByteStreamControllerClose(controller);
        if (controller.PendingPullIntos.Count > 0)
        {
            ReadableStreamOps.ReadableByteStreamControllerRespond(controller, 0);
        }
    }
}

/// <summary>The bodies and signals of script <c>Request</c> and
/// <c>Response</c> objects, keyed by their implementation.</summary>
internal static class FetchBodies
{
    private static readonly ConditionalWeakTable<object, FetchBody> Bodies = [];

    public static FetchBody? Of(object message) => Bodies.TryGetValue(message, out var body) ? body : null;

    public static void Set(object message, FetchBody? body)
    {
        if (body is not null)
        {
            Bodies.AddOrUpdate(message, body);
        }
    }

    /// <summary>The <c>body</c> getter.</summary>
    public static JsValue BodyValue(JsRealm realm, object message) =>
        Of(message) is { } body ? IdlInterfaces.Wrap(realm, body.Stream(realm)) : JsValue.Null;

    /// <summary>The <c>bodyUsed</c> getter.</summary>
    public static bool Used(object message) => Of(message) is { Disturbed: true };

    /// <summary>"Consume body": reads every byte, then converts them. The
    /// promise rejects with a TypeError when the body is unusable or a chunk is
    /// not a <c>Uint8Array</c>, and with what <paramref name="convert"/> throws.</summary>
    public static JsPromise Consume(JsRealm realm, object message, Func<byte[], JsValue> convert)
    {
        var promise = StreamPromises.New(realm);
        void Finish(byte[] bytes)
        {
            try
            {
                StreamPromises.Resolve(realm, promise, convert(bytes));
            }
            catch (JsThrow ex)
            {
                StreamPromises.Reject(realm, promise, ex.Value);
            }
        }

        var body = Of(message);
        if (body is null)
        {
            Finish([]);
            return promise;
        }

        if (body.Unusable)
        {
            StreamPromises.Reject(realm, promise, realm.NewTypeError("Body already consumed"));
            return promise;
        }

        var reader = ReadableStreamOps.AcquireReadableStreamDefaultReader(body.Stream(realm));
        var bytes = new MemoryStream();
        ReadRequest? request = null;
        request = new ReadRequest(chunk =>
        {
            if (chunk.IsObject && chunk.AsObject is JsTypedArray { Kind: JsTypedArrayKind.Uint8 } array)
            {
                bytes.Write(array.IsOutOfBounds ? [] : array.Buffer.GetSpan(array.ByteOffset, array.ByteLength));

                // The Streams Standard warns that reading the next chunk from
                // these steps recurses once per queued chunk.
                realm.Microtasks.Enqueue(() => ReadableStreamOps.ReadableStreamDefaultReaderRead(reader, request!));
                return;
            }

            var error = realm.NewTypeError("A body chunk is not a Uint8Array.");
            StreamPromises.MarkAsHandled(ReadableStreamOps.ReadableStreamReaderGenericCancel(reader, error));
            StreamPromises.Reject(realm, promise, error);
        }, () => Finish(bytes.ToArray()), reason => StreamPromises.Reject(realm, promise, reason));
        ReadableStreamOps.ReadableStreamDefaultReaderRead(reader, request);
        return promise;
    }

    /// <summary>A byte stream fed by a response body arriving on the network.
    /// Each pull reads once from the network off the script thread and
    /// enqueues what arrived, so nothing is read ahead of script.
    /// <paramref name="finished"/> runs on the script thread once the body ends,
    /// errors or is canceled.</summary>
    public static NetworkBody FromNetwork(JsRuntime runtime, NetworkResponse response, Stream body, Action finished) =>
        new(runtime, response, body, finished);

    /// <summary>A body whose stream reads from the network. The connection
    /// closes when the body ends, errors, is canceled or aborted, or the page
    /// shuts down.</summary>
    internal sealed class NetworkBody
    {
        private const int ChunkSize = 64 * 1024;

        private readonly JsRuntime _runtime;
        private readonly NetworkResponse _response;
        private readonly Stream _source;
        private readonly Action _finished;
        private readonly ReadableStream _stream;
        private readonly CancellationTokenSource _cancel = new();
        private readonly CancellationTokenRegistration _shutdown;
        private readonly byte[] _buffer = new byte[ChunkSize];
        private int _released;
        private bool _finishedRan;

        internal NetworkBody(JsRuntime runtime, NetworkResponse response, Stream source, Action finished)
        {
            _runtime = runtime;
            _response = response;
            _source = source;
            _finished = finished;
            var realm = runtime.Realm;
            ReadableStream? stream = null;
            stream = ReadableStreamOps.CreateReadableByteStream(realm, static () => JsValue.Undefined, () => Pull(stream!), reason =>
            {
                Finish();
                return StreamPromises.ResolvedWithUndefined(realm);
            });
            _stream = stream;
            Body = FetchBody.FromStream(stream);
            _shutdown = WebSocketBinding.Lifetime(runtime).Register(Release);
        }

        public FetchBody Body { get; }

        /// <summary>Errors the stream with <paramref name="reason"/> and closes
        /// the connection. A clone's branches see the error through the tee.</summary>
        public void Abort(JsValue reason)
        {
            if (_stream.State == ReadableStreamState.Readable)
            {
                ReadableStreamOps.ReadableByteStreamControllerError((ReadableByteStreamController)_stream.Controller, reason);
            }

            Finish();
        }

        private JsPromise Pull(ReadableStream stream)
        {
            var realm = _runtime.Realm;
            var promise = StreamPromises.New(realm);
            var pending = FetchBinding.TrackFetch(_runtime);
            var token = _cancel.Token;
            _ = Task.Run(async () =>
            {
                int read = 0;
                Exception? failure = null;
                try
                {
                    read = await _source.ReadAsync(_buffer, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
                {
                    failure = ex;
                }

                WindowEventLoop.Post(realm, () => _runtime.WithActiveVm(() => Deliver(stream, promise, read, failure)));
                pending.Dispose();
            }, CancellationToken.None);
            return promise;
        }

        private void Deliver(ReadableStream stream, JsPromise promise, int read, Exception? failure)
        {
            var realm = _runtime.Realm;
            var controller = (ReadableByteStreamController)stream.Controller;
            if (stream.State == ReadableStreamState.Readable && Volatile.Read(ref _released) == 0)
            {
                if (failure is not null)
                {
                    ReadableStreamOps.ReadableByteStreamControllerError(controller, realm.NewTypeError("The connection closed before the body ended."));
                    Finish();
                }
                else if (read == 0)
                {
                    FetchBody.Close(controller);
                    Finish();
                }
                else
                {
                    ReadableStreamOps.ReadableByteStreamControllerEnqueue(controller, TypedArrayCtors.CreateUint8Array(realm, _buffer.AsSpan(0, read)));
                }
            }

            StreamPromises.Resolve(realm, promise, JsValue.Undefined);
        }

        // Script thread only.
        private void Finish()
        {
            Release();
            if (!_finishedRan)
            {
                _finishedRan = true;
                _finished();
            }
        }

        private void Release()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
            {
                return;
            }

            _shutdown.Unregister();
            _cancel.Cancel();
            _ = _response.DisposeAsync().AsTask();
        }
    }
}
