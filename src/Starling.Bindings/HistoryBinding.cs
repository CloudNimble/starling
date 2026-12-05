// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom.Events;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

public static class HistoryBinding
{
    /// <summary>Expose the host's entry list and return its same-document traversal operation.</summary>
    public static Func<int, bool> Install(JsRuntime runtime, SessionHistory history)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(history);
        var realm = runtime.Realm;
        HistoryBindings.Install(realm);
        realm.GlobalObject.DefineOwnProperty("history",
            PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, history), writable: true, enumerable: true, configurable: true));
        return delta => HistoryBindings.Traverse(realm, history, delta);
    }
}

internal static partial class HistoryBindings
{
    private sealed class StateCache
    {
        public SerializedValue? Serialized;
        public JsValue Deserialized = JsValue.Null;
    }

    // Cache on the wrapper, not the host history: each realm owns its JS values.
    private static readonly ConditionalWeakTable<JsObject, StateCache> States = [];

    private static partial JsValue HistoryState(JsRealm realm, SessionHistory self, JsObject wrapper)
    {
        var cache = States.GetValue(wrapper, static _ => new StateCache());
        if (!ReferenceEquals(cache.Serialized, self.State))
        {
            cache.Deserialized = StructuredClone.Deserialize(((IdlInterfaces.PlatformObject)wrapper).Realm, self.State);
            cache.Serialized = self.State;
        }

        return cache.Deserialized;
    }

    internal static bool Traverse(JsRealm realm, SessionHistory history, int delta)
    {
        if (!history.TryTraverseSameDocument(delta))
        {
            return false;
        }

        var target = EventTargetBinding.ResolveHost(JsValue.Object(realm.GlobalObject));
        target?.DispatchEvent(new PopStateEvent("popstate")
        {
            IsTrusted = true,
            State = HistoryState(realm, history, IdlInterfaces.Wrap(realm, history).AsObject),
        });
        return true;
    }

    private static partial JsValue HistoryGo(JsRealm realm, SessionHistory self, JsObject wrapper, int delta)
    {
        Traverse(((IdlInterfaces.PlatformObject)wrapper).Realm, self, delta);
        return JsValue.Undefined;
    }

    private static partial JsValue HistoryBack(JsRealm realm, SessionHistory self, JsObject wrapper) => HistoryGo(realm, self, wrapper, -1);

    private static partial JsValue HistoryForward(JsRealm realm, SessionHistory self, JsObject wrapper) => HistoryGo(realm, self, wrapper, 1);

    private static partial JsValue HistoryPushState(JsRealm realm, SessionHistory self, JsObject wrapper, JsValue data, string unused, string? url) =>
        Mutate(realm, self, data, url, replace: false);

    private static partial JsValue HistoryReplaceState(JsRealm realm, SessionHistory self, JsObject wrapper, JsValue data, string unused, string? url) =>
        Mutate(realm, self, data, url, replace: true);

    private static JsValue Mutate(JsRealm realm, SessionHistory history, JsValue data, string? url, bool replace)
    {
        var resolved = history.ResolveUrl(url);
        if (!history.TryUpdateState(resolved, StructuredClone.Serialize(realm, data), replace))
        {
            throw DomExceptionBinding.Throw(realm, "SecurityError", "History cannot rewrite this URL.");
        }

        return JsValue.Undefined;
    }
}
