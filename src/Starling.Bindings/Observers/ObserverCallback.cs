// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static class ObserverCallback
{
    internal static JsValue Require(JsRealm realm, JsValue[] args, string name)
    {
        var callback = IdlMarshal.Argument(args, 0);
        return AbstractOperations.IsCallable(callback) ? callback : throw new JsThrow(realm.NewTypeError($"{name} requires a callback function"));
    }

    internal static void Deliver(JsRealm realm, JsValue callback, object observer, JsValue records, string name)
    {
        var wrapper = IdlInterfaces.Wrap(realm, observer);
        realm.OwnerRuntime!.WithActiveVm(() =>
        {
            try
            {
                AbstractOperations.Call(realm.ActiveVm, callback, wrapper, [records, wrapper]);
            }
            catch (JsThrow ex)
            {
                realm.ConsoleSink(ConsoleLevel.Error, $"Uncaught (in {name}) {JsValue.ToStringValue(ex.Value)}");
            }
            catch (Exception ex)
            {
                realm.ConsoleSink(ConsoleLevel.Error, $"Uncaught (in {name}) {ex.Message}");
            }
        });
    }
}
