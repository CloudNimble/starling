// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;

namespace Starling.Bindings.Streams;

/// <summary><see href="https://streams.spec.whatwg.org/#rs-default-controller-class"/>.</summary>
internal sealed class ReadableStreamDefaultController(JsRealm realm) : ReadableStreamController
{
    private ReadableStream? _stream;

    public JsRealm Realm { get; } = realm;

    public ReadableStream Stream
    {
        get => _stream ?? throw new InvalidOperationException("The controller is not set up.");
        set => _stream = value;
    }

    public QueueWithSizes Queue { get; } = new();

    public bool Started { get; set; }

    public bool CloseRequested { get; set; }

    public bool PullAgain { get; set; }

    public bool Pulling { get; set; }

    public double StrategyHighWaterMark { get; set; }

    /// <summary>Null once ReadableStreamDefaultControllerClearAlgorithms runs.</summary>
    public SizeAlgorithm? StrategySizeAlgorithm { get; set; }

    public PromiseAlgorithm? PullAlgorithm { get; set; }

    public PromiseAlgorithmWithArgument? CancelAlgorithm { get; set; }

    /// <summary>The <c>desiredSize</c> getter.</summary>
    public double? DesiredSize => ReadableStreamOps.ReadableStreamDefaultControllerGetDesiredSize(this);

    /// <summary>The <c>close()</c> method.</summary>
    public void Close()
    {
        if (!ReadableStreamOps.ReadableStreamDefaultControllerCanCloseOrEnqueue(this))
        {
            throw StreamSupport.TypeError(Realm, "The stream is not in a state that permits close.");
        }

        ReadableStreamOps.ReadableStreamDefaultControllerClose(this);
    }

    /// <summary>The <c>enqueue(chunk)</c> method.</summary>
    public void Enqueue(JsValue chunk)
    {
        if (!ReadableStreamOps.ReadableStreamDefaultControllerCanCloseOrEnqueue(this))
        {
            throw StreamSupport.TypeError(Realm, "The stream is not in a state that permits enqueue.");
        }

        ReadableStreamOps.ReadableStreamDefaultControllerEnqueue(this, chunk);
    }

    /// <summary>The <c>error(e)</c> method.</summary>
    public void Error(JsValue e) => ReadableStreamOps.ReadableStreamDefaultControllerError(this, e);

    public override JsPromise CancelSteps(JsValue reason)
    {
        Queue.Reset();
        var result = CancelAlgorithm!(reason);
        ReadableStreamOps.ReadableStreamDefaultControllerClearAlgorithms(this);
        return result;
    }

    public override void PullSteps(ReadRequest readRequest)
    {
        var stream = Stream;
        if (Queue.Count > 0)
        {
            var chunk = Queue.Dequeue();
            if (CloseRequested && Queue.Count == 0)
            {
                ReadableStreamOps.ReadableStreamDefaultControllerClearAlgorithms(this);
                ReadableStreamOps.ReadableStreamClose(stream);
            }
            else
            {
                ReadableStreamOps.ReadableStreamDefaultControllerCallPullIfNeeded(this);
            }

            readRequest.ChunkSteps(chunk);
        }
        else
        {
            ReadableStreamOps.ReadableStreamAddReadRequest(stream, readRequest);
            ReadableStreamOps.ReadableStreamDefaultControllerCallPullIfNeeded(this);
        }
    }

    public override void ReleaseSteps()
    {
    }
}

internal static partial class ReadableStreamOps
{
    public static void ReadableStreamDefaultControllerCallPullIfNeeded(ReadableStreamDefaultController controller)
    {
        if (!ReadableStreamDefaultControllerShouldCallPull(controller))
        {
            return;
        }

        if (controller.Pulling)
        {
            controller.PullAgain = true;
            return;
        }

        controller.Pulling = true;
        StreamNesting.Run(controller.Realm, () =>
        {
            // A deferred pull finds the algorithms cleared when the stream closed or errored first.
            if (controller.PullAlgorithm is not { } pull)
            {
                controller.Pulling = false;
                return;
            }

            StreamPromises.Upon(controller.Realm, pull(), _ =>
            {
                controller.Pulling = false;
                if (controller.PullAgain)
                {
                    controller.PullAgain = false;
                    ReadableStreamDefaultControllerCallPullIfNeeded(controller);
                }
            }, e => ReadableStreamDefaultControllerError(controller, e));
        });
    }

    public static bool ReadableStreamDefaultControllerShouldCallPull(ReadableStreamDefaultController controller)
    {
        var stream = controller.Stream;
        if (!ReadableStreamDefaultControllerCanCloseOrEnqueue(controller) || !controller.Started)
        {
            return false;
        }

        if (IsReadableStreamLocked(stream) && ReadableStreamGetNumReadRequests(stream) > 0)
        {
            return true;
        }

        return ReadableStreamDefaultControllerGetDesiredSize(controller) > 0;
    }

    public static void ReadableStreamDefaultControllerClearAlgorithms(ReadableStreamDefaultController controller)
    {
        controller.PullAlgorithm = null;
        controller.CancelAlgorithm = null;
        controller.StrategySizeAlgorithm = null;
    }

    public static void ReadableStreamDefaultControllerClose(ReadableStreamDefaultController controller)
    {
        if (!ReadableStreamDefaultControllerCanCloseOrEnqueue(controller))
        {
            return;
        }

        controller.CloseRequested = true;
        if (controller.Queue.Count == 0)
        {
            ReadableStreamDefaultControllerClearAlgorithms(controller);
            ReadableStreamClose(controller.Stream);
        }
    }

    public static void ReadableStreamDefaultControllerEnqueue(ReadableStreamDefaultController controller, JsValue chunk)
    {
        if (!ReadableStreamDefaultControllerCanCloseOrEnqueue(controller))
        {
            return;
        }

        var stream = controller.Stream;
        if (IsReadableStreamLocked(stream) && ReadableStreamGetNumReadRequests(stream) > 0)
        {
            ReadableStreamFulfillReadRequest(stream, chunk, done: false);
        }
        else
        {
            double chunkSize;
            try
            {
                chunkSize = controller.StrategySizeAlgorithm!(chunk);
            }
            catch (JsThrow ex)
            {
                ReadableStreamDefaultControllerError(controller, ex.Value);
                throw;
            }

            try
            {
                controller.Queue.EnqueueValueWithSize(controller.Realm, chunk, chunkSize);
            }
            catch (JsThrow ex)
            {
                ReadableStreamDefaultControllerError(controller, ex.Value);
                throw;
            }
        }

        ReadableStreamDefaultControllerCallPullIfNeeded(controller);
    }

    public static void ReadableStreamDefaultControllerError(ReadableStreamDefaultController controller, JsValue e)
    {
        var stream = controller.Stream;
        if (stream.State != ReadableStreamState.Readable)
        {
            return;
        }

        controller.Queue.Reset();
        ReadableStreamDefaultControllerClearAlgorithms(controller);
        ReadableStreamError(stream, e);
    }

    public static double? ReadableStreamDefaultControllerGetDesiredSize(ReadableStreamDefaultController controller) =>
        controller.Stream.State switch
        {
            ReadableStreamState.Errored => null,
            ReadableStreamState.Closed => 0,
            _ => controller.StrategyHighWaterMark - controller.Queue.TotalSize,
        };

    public static bool ReadableStreamDefaultControllerHasBackpressure(ReadableStreamDefaultController controller) =>
        !ReadableStreamDefaultControllerShouldCallPull(controller);

    public static bool ReadableStreamDefaultControllerCanCloseOrEnqueue(ReadableStreamDefaultController controller) =>
        !controller.CloseRequested && controller.Stream.State == ReadableStreamState.Readable;

    public static void SetUpReadableStreamDefaultController(ReadableStream stream, ReadableStreamDefaultController controller,
        StartAlgorithm startAlgorithm, PromiseAlgorithm pullAlgorithm, PromiseAlgorithmWithArgument cancelAlgorithm,
        double highWaterMark, SizeAlgorithm sizeAlgorithm)
    {
        var realm = controller.Realm;
        controller.Stream = stream;
        controller.Queue.Reset();
        controller.Started = false;
        controller.CloseRequested = false;
        controller.PullAgain = false;
        controller.Pulling = false;
        controller.StrategySizeAlgorithm = sizeAlgorithm;
        controller.StrategyHighWaterMark = highWaterMark;
        controller.PullAlgorithm = pullAlgorithm;
        controller.CancelAlgorithm = cancelAlgorithm;
        stream.Controller = controller;
        var startResult = startAlgorithm();
        var startPromise = StreamPromises.ResolvedWith(realm, startResult);
        StreamPromises.Upon(realm, startPromise, _ =>
        {
            controller.Started = true;
            ReadableStreamDefaultControllerCallPullIfNeeded(controller);
        }, r => ReadableStreamDefaultControllerError(controller, r));
    }

    /// <summary>SetUpReadableStreamDefaultControllerFromUnderlyingSource.</summary>
    public static void SetUpReadableStreamDefaultControllerFromUnderlyingSource(ReadableStream stream, JsValue underlyingSource,
        UnderlyingSource underlyingSourceDict, double highWaterMark, SizeAlgorithm sizeAlgorithm)
    {
        var realm = stream.Realm;
        var controller = new ReadableStreamDefaultController(realm);
        var wrapper = IdlInterfaces.Wrap(realm, controller);
        var (startAlgorithm, pullAlgorithm, cancelAlgorithm) = underlyingSourceDict.Algorithms(realm, underlyingSource, wrapper);
        SetUpReadableStreamDefaultController(stream, controller, startAlgorithm, pullAlgorithm, cancelAlgorithm, highWaterMark, sizeAlgorithm);
    }
}

/// <summary>The converted <c>UnderlyingSource</c> dictionary.</summary>
internal sealed record UnderlyingSource(JsValue? Start, JsValue? Pull, JsValue? Cancel, bool IsBytes, ulong? AutoAllocateChunkSize)
{
    /// <summary>Web IDL dictionary conversion. Members are read in lexicographic order.</summary>
    public static UnderlyingSource Convert(JsRealm realm, JsValue value)
    {
        var dictionary = IdlMarshal.ToDictionary(realm, value, "UnderlyingSource");
        var autoAllocate = IdlMarshal.DictionaryMember(realm, dictionary, "autoAllocateChunkSize");
        ulong? chunkSize = autoAllocate.IsUndefined ? null : ByteStreamSupport.EnforceRangeUnsignedLongLong(realm, autoAllocate);
        var cancel = StreamSupport.OptionalCallback(realm, dictionary, "UnderlyingSource", "cancel");
        var pull = StreamSupport.OptionalCallback(realm, dictionary, "UnderlyingSource", "pull");
        var start = StreamSupport.OptionalCallback(realm, dictionary, "UnderlyingSource", "start");
        var type = IdlMarshal.DictionaryMember(realm, dictionary, "type");
        bool isBytes = false;
        if (!type.IsUndefined)
        {
            isBytes = IdlMarshal.ToDomString(realm, type) == "bytes"
                ? true
                : throw StreamSupport.TypeError(realm, "The provided value is not a valid ReadableStreamType.");
        }

        return new UnderlyingSource(start, pull, cancel, isBytes, chunkSize);
    }

    /// <summary>The start, pull and cancel algorithms that call the source's
    /// methods with <paramref name="underlyingSource"/> as this.</summary>
    public (StartAlgorithm Start, PromiseAlgorithm Pull, PromiseAlgorithmWithArgument Cancel) Algorithms(
        JsRealm realm, JsValue underlyingSource, JsValue controller)
    {
        StartAlgorithm startAlgorithm = static () => JsValue.Undefined;
        PromiseAlgorithm pullAlgorithm = () => StreamPromises.ResolvedWithUndefined(realm);
        PromiseAlgorithmWithArgument cancelAlgorithm = _ => StreamPromises.ResolvedWithUndefined(realm);
        if (Start is { } start)
        {
            startAlgorithm = () => StreamSupport.Invoke(realm, start, underlyingSource, controller);
        }

        if (Pull is { } pull)
        {
            pullAlgorithm = () => StreamSupport.InvokePromise(realm, pull, underlyingSource, controller);
        }

        if (Cancel is { } cancel)
        {
            cancelAlgorithm = reason => StreamSupport.InvokePromise(realm, cancel, underlyingSource, reason);
        }

        return (startAlgorithm, pullAlgorithm, cancelAlgorithm);
    }
}
