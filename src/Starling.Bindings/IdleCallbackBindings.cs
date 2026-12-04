// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Js.Runtime;
using Starling.Loop;

namespace Starling.Bindings;

/// <summary>
/// requestIdleCallback §4 — bridges <c>requestIdleCallback</c> and
/// <c>cancelIdleCallback</c> to the idle queue of a <see cref="WebEventLoop"/>.
/// </summary>
internal static partial class IdleCallbackBindings
{
    private static readonly ConditionalWeakTable<JsRealm, Host> Hosts = new();

    internal static void Install(JsRuntime runtime, WebEventLoop loop)
    {
        Hosts.AddOrUpdate(runtime.Realm, new Host(runtime, loop));
        Install(runtime.Realm);
    }

    private static partial JsValue WindowRequestIdleCallback(JsRealm realm, JsValue[] args)
    {
        var callback = args[0];
        if (!AbstractOperations.IsCallable(callback))
        {
            throw new JsThrow(realm.NewTypeError("requestIdleCallback: the callback is not a function."));
        }

        int? timeout = null;
        if (IdlMarshal.ToDictionary(realm, IdlMarshal.Argument(args, 1), "IdleRequestOptions") is { } options
            && IdlMarshal.DictionaryMember(realm, options, "timeout") is { IsUndefined: false } member)
        {
            timeout = (int)Math.Min(AbstractOperations.ToUint32(realm, member), int.MaxValue);
        }

        var host = HostFor(realm);
        return JsValue.Number(host.Loop.RequestIdleCallback(deadline => Invoke(host.Runtime, callback, deadline), timeout));
    }

    private static partial JsValue WindowCancelIdleCallback(JsRealm realm, int handle)
    {
        HostFor(realm).Loop.CancelIdleCallback(handle);
        return JsValue.Undefined;
    }

    private static Host HostFor(JsRealm realm) =>
        Hosts.TryGetValue(realm, out var host) ? host : throw new InvalidOperationException("The realm has no event loop.");

    private static void Invoke(JsRuntime runtime, JsValue callback, IdleDeadline deadline)
    {
        var realm = runtime.Realm;
        runtime.WithActiveVm(() =>
        {
            try
            {
                AbstractOperations.Call(realm.ActiveVm, callback, JsValue.Undefined, [IdlInterfaces.Wrap(realm, deadline)]);
            }
            catch (JsThrow thrown)
            {
                EventTargetBinding.ReportException(realm, thrown.Value, "Uncaught (in idle callback)");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                realm.ConsoleSink(ConsoleLevel.Error, $"Uncaught (in idle callback) {ex.Message}");
            }
        });
    }

    private sealed record Host(JsRuntime Runtime, WebEventLoop Loop);
}
