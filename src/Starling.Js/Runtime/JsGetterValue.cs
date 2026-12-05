// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Js.Runtime;

/// <summary>
/// The object a native getter returns while its host holds one, so a read can
/// skip the call. A call to a <see cref="JsNativeFunction"/> whose
/// <see cref="JsNativeFunction.Result"/> holds an object returns that object
/// without running the body, whatever the receiver and arguments. The host
/// clears it whenever the getter's result can change, and the body then
/// computes the next one.
/// </summary>
public sealed class JsGetterValue
{
    private JsObject? _held;

    public void Hold(JsObject value) => _held = value ?? throw new ArgumentNullException(nameof(value));

    public void Clear() => _held = null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGet(out JsValue value)
    {
        if (_held is { } held)
        {
            value = JsValue.Object(held);
            return true;
        }

        value = default;
        return false;
    }
}
