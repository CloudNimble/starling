// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Runtime;

/// <summary>
/// The value a native getter returns while its host holds one, so a read can
/// skip the call. A call to a <see cref="JsNativeFunction"/> whose
/// <see cref="JsNativeFunction.Result"/> holds a value returns that value
/// without running the body, whatever the receiver and arguments. The host
/// clears the value whenever the getter's result can change, and the body then
/// computes the next one.
/// </summary>
public sealed class JsGetterValue
{
    private JsValue _value;
    private bool _held;

    public void Hold(JsValue value)
    {
        _value = value;
        _held = true;
    }

    public void Clear()
    {
        _value = default;
        _held = false;
    }

    internal bool TryGet(out JsValue value)
    {
        value = _value;
        return _held;
    }
}
