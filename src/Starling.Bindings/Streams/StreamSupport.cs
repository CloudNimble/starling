// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;

namespace Starling.Bindings.Streams;

/// <summary>Returns the result of the underlying source's or sink's start method.
/// Throws <see cref="JsThrow"/> when that method throws.</summary>
internal delegate JsValue StartAlgorithm();

/// <summary>Returns a promise and never throws.</summary>
internal delegate JsPromise PromiseAlgorithm();

/// <summary>Returns a promise and never throws.</summary>
internal delegate JsPromise PromiseAlgorithmWithArgument(JsValue argument);

/// <summary>Returns the size of a chunk. Throws <see cref="JsThrow"/> when the
/// strategy's size function throws.</summary>
internal delegate double SizeAlgorithm(JsValue chunk);

/// <summary>The chunk, close and error steps of a read request
/// (<see href="https://streams.spec.whatwg.org/#read-request"/>).</summary>
internal sealed record ReadRequest(Action<JsValue> ChunkSteps, Action CloseSteps, Action<JsValue> ErrorSteps);

/// <summary>A read-into request. Its close steps receive the view that holds
/// the bytes read before the stream closed, or undefined.</summary>
internal sealed record ReadIntoRequest(Action<JsValue> ChunkSteps, Action<JsValue> CloseSteps, Action<JsValue> ErrorSteps);

/// <summary>The members of a <c>QueuingStrategy</c> dictionary that are present.</summary>
internal sealed record QueuingStrategy(double? HighWaterMark, JsValue? Size);

/// <summary>A queue of values with sizes
/// (<see href="https://streams.spec.whatwg.org/#queue-with-sizes"/>).</summary>
internal sealed class QueueWithSizes
{
    private readonly Queue<(JsValue Value, double Size)> _queue = new();

    public double TotalSize { get; private set; }

    public int Count => _queue.Count;

    /// <summary>DequeueValue.</summary>
    public JsValue Dequeue()
    {
        var (value, size) = _queue.Dequeue();
        TotalSize -= size;
        if (TotalSize < 0)
        {
            TotalSize = 0;
        }

        return value;
    }

    /// <summary>EnqueueValueWithSize. Throws a RangeError for a size that is
    /// not a finite, non-negative number.</summary>
    public void EnqueueValueWithSize(JsRealm realm, JsValue value, double size)
    {
        if (!StreamSupport.IsNonNegativeNumber(size) || double.IsPositiveInfinity(size))
        {
            throw new JsThrow(realm.NewRangeError("The size of a chunk must be a finite, non-negative number."));
        }

        _queue.Enqueue((value, size));
        TotalSize += size;
    }

    /// <summary>PeekQueueValue.</summary>
    public JsValue Peek() => _queue.Peek().Value;

    /// <summary>ResetQueue.</summary>
    public void Reset()
    {
        _queue.Clear();
        TotalSize = 0;
    }
}

/// <summary>Conversions and abstract operations shared by all stream types.</summary>
internal static class StreamSupport
{
    public static bool IsNonNegativeNumber(double value) => !double.IsNaN(value) && value >= 0;

    /// <summary>Web IDL conversion of a <c>QueuingStrategy</c> dictionary. Reads
    /// <c>highWaterMark</c>, then <c>size</c>.</summary>
    public static QueuingStrategy ToQueuingStrategy(JsRealm realm, JsValue value)
    {
        var dictionary = IdlMarshal.ToDictionary(realm, value, "QueuingStrategy");
        var highWaterMark = IdlMarshal.DictionaryMember(realm, dictionary, "highWaterMark");
        double? mark = highWaterMark.IsUndefined ? null : AbstractOperations.ToNumber(realm, highWaterMark);
        var size = OptionalCallback(realm, dictionary, "QueuingStrategy", "size");
        return new QueuingStrategy(mark, size);
    }

    /// <summary>Reads a callback function member of a dictionary. Returns null
    /// when it is absent, and throws a TypeError when it is not callable.</summary>
    public static JsValue? OptionalCallback(JsRealm realm, JsObject? dictionary, string typeName, string member)
    {
        var value = IdlMarshal.DictionaryMember(realm, dictionary, member);
        if (value.IsUndefined)
        {
            return null;
        }

        return AbstractOperations.IsCallable(value)
            ? value
            : throw new JsThrow(realm.NewTypeError($"Failed to read the '{member}' property from '{typeName}': The provided value is not a function."));
    }

    /// <summary>ExtractHighWaterMark.</summary>
    public static double ExtractHighWaterMark(JsRealm realm, QueuingStrategy strategy, double defaultHighWaterMark)
    {
        if (strategy.HighWaterMark is not { } mark)
        {
            return defaultHighWaterMark;
        }

        return double.IsNaN(mark) || mark < 0
            ? throw new JsThrow(realm.NewRangeError("The highWaterMark must be a non-negative number."))
            : mark;
    }

    /// <summary>ExtractSizeAlgorithm.</summary>
    public static SizeAlgorithm ExtractSizeAlgorithm(JsRealm realm, QueuingStrategy strategy)
    {
        if (strategy.Size is not { } size)
        {
            return static _ => 1;
        }

        return chunk => AbstractOperations.ToNumber(realm,
            AbstractOperations.Call(realm.ActiveVm, size, JsValue.Undefined, [chunk]));
    }

    /// <summary>Invokes a callback function whose return type is <c>any</c>.
    /// Exceptions propagate.</summary>
    public static JsValue Invoke(JsRealm realm, JsValue callback, JsValue thisValue, params JsValue[] args) =>
        AbstractOperations.Call(realm.ActiveVm, callback, thisValue, args);

    /// <summary>Invokes a callback function whose return type is
    /// <c>Promise&lt;undefined&gt;</c>: an exception becomes a rejected promise,
    /// and the result is converted to a new promise that adopts it.</summary>
    public static JsPromise InvokePromise(JsRealm realm, JsValue callback, JsValue thisValue, params JsValue[] args)
    {
        JsValue result;
        try
        {
            result = AbstractOperations.Call(realm.ActiveVm, callback, thisValue, args);
        }
        catch (JsThrow ex)
        {
            return StreamPromises.RejectedWith(realm, ex.Value);
        }

        return StreamPromises.ResolvedWith(realm, result);
    }

    /// <summary>Runs <paramref name="step"/> and turns a thrown exception into a
    /// rejected promise, as an abrupt completion of a promise-returning
    /// algorithm does.</summary>
    public static JsPromise Catching(JsRealm realm, Func<JsPromise> step)
    {
        try
        {
            return step();
        }
        catch (JsThrow ex)
        {
            return StreamPromises.RejectedWith(realm, ex.Value);
        }
    }

    public static JsThrow TypeError(JsRealm realm, string message) => new(realm.NewTypeError(message));

    public static JsThrow RangeError(JsRealm realm, string message) => new(realm.NewRangeError(message));

    /// <summary>A plain object with <c>value</c> and <c>done</c> data properties,
    /// as a <c>ReadableStreamReadResult</c> dictionary or an iterator result.</summary>
    public static JsValue ReadResult(JsRealm realm, JsValue value, bool done)
    {
        var result = realm.NewOrdinaryObject();
        result.DefineOwnProperty("value", PropertyDescriptor.Data(value, writable: true, enumerable: true, configurable: true));
        result.DefineOwnProperty("done", PropertyDescriptor.Data(JsValue.Boolean(done), writable: true, enumerable: true, configurable: true));
        return JsValue.Object(result);
    }

    /// <summary>Converts a nullable <c>unrestricted double</c> result.</summary>
    public static JsValue NullableNumber(double? value) => value is { } number ? JsValue.Number(number) : JsValue.Null;
}

/// <summary>
/// Runs stream steps that can start the same steps on another stream. A tee
/// branch pulls from its parent within its own pull, a parent that closes
/// closes its branches within its close steps, and canceling both branches
/// cancels the parent within the cancel steps, so a chain of tees nests one
/// set of native frames per link. Past <see cref="MaxNesting"/> nested steps,
/// the next step runs in a microtask from a shallow stack instead. The streams
/// give the same chunks in the same order, later.
/// </summary>
internal static class StreamNesting
{
    internal const int MaxNesting = 256;

    [ThreadStatic]
    private static int t_depth;

    public static void Run(JsRealm realm, Action steps)
    {
        if (t_depth >= MaxNesting)
        {
            realm.Microtasks.Enqueue(() => Run(realm, steps));
            return;
        }

        t_depth++;
        try
        {
            steps();
        }
        finally
        {
            t_depth--;
        }
    }
}
