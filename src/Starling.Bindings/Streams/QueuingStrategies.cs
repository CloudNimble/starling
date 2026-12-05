// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Js.Runtime;

namespace Starling.Bindings.Streams;

/// <summary><see href="https://streams.spec.whatwg.org/#blqs-class"/>.</summary>
internal sealed class ByteLengthQueuingStrategy(double highWaterMark)
{
    private static readonly ConditionalWeakTable<JsRealm, JsObject> SizeFunctions = [];

    public double HighWaterMark { get; } = highWaterMark;

    /// <summary>The byte length queuing strategy size function of
    /// <paramref name="realm"/>, created once per global.</summary>
    public static JsValue SizeFunction(JsRealm realm) =>
        JsValue.Object(SizeFunctions.GetValue(realm, static r => new JsNativeFunction(r, "size", 1, (_, args) =>
        {
            // GetV(chunk, "byteLength").
            var chunk = IdlMarshal.Argument(args, 0);
            return AbstractOperations.Get(r.ActiveVm, AbstractOperations.ToObject(r, chunk), "byteLength", chunk);
        })));
}

/// <summary><see href="https://streams.spec.whatwg.org/#cqs-class"/>.</summary>
internal sealed class CountQueuingStrategy(double highWaterMark)
{
    private static readonly ConditionalWeakTable<JsRealm, JsObject> SizeFunctions = [];

    public double HighWaterMark { get; } = highWaterMark;

    /// <summary>The count queuing strategy size function of
    /// <paramref name="realm"/>, created once per global.</summary>
    public static JsValue SizeFunction(JsRealm realm) =>
        JsValue.Object(SizeFunctions.GetValue(realm, static r => new JsNativeFunction(r, "size", 0, (_, _) => JsValue.Number(1))));
}
