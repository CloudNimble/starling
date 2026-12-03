// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal abstract class IdlCallbackInterface(JsRealm realm, JsValue value, string name)
{
    protected JsRealm Realm { get; } = realm;
    internal JsValue Value { get; } = value.IsObject ? value : throw new JsThrow(realm.NewTypeError($"{name} requires an object"));

    protected T CallOperation<T>(string operation, JsValue[] arguments, Func<JsRealm, JsValue, T> convert)
    {
        var vm = Realm.ActiveVm ?? new JsVm(Realm.OwnerRuntime!);
        bool callable = AbstractOperations.IsCallable(Value);
        var conversionRealm = callable ? AbstractOperations.GetFunctionRealm(Realm, Value.AsObject) : Realm;
        var fn = callable ? Value : AbstractOperations.Get(vm, Value.AsObject, operation, Value);
        var returned = AbstractOperations.Call(vm, fn, callable ? JsValue.Undefined : Value, arguments);
        return convert(conversionRealm, returned);
    }
}

internal abstract class IdlCallbackFunction(JsRealm realm, JsValue value, string name)
{
    internal JsRealm Realm { get; } = realm;
    private readonly JsValue _function = AbstractOperations.IsCallable(value) ? value : throw new JsThrow(realm.NewTypeError($"{name} requires a callable"));

    protected void Report(JsValue thisValue, Func<JsRealm, JsValue[]> arguments)
    {
        var callbackRealm = Realm;
        Realm.OwnerRuntime!.WithActiveVm(() =>
        {
            try
            {
                callbackRealm = AbstractOperations.GetFunctionRealm(Realm, _function.AsObject);
                AbstractOperations.Call(Realm.ActiveVm, _function, thisValue, arguments(callbackRealm));
            }
            catch (JsThrow ex)
            {
                callbackRealm.ConsoleSink(ConsoleLevel.Error, $"Uncaught (in {name}) {JsValue.ToStringValue(ex.Value)}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                callbackRealm.ConsoleSink(ConsoleLevel.Error, $"Uncaught (in {name}) {ex.Message}");
            }
        });
    }
}
