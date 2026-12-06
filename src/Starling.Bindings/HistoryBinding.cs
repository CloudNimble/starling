// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Dom.Events;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

public static class HistoryBinding
{
    /// <summary>Expose the host's entry list and return the traversal that the host's back and
    /// forward controls start. It returns false when the target entry belongs to another document.</summary>
    public static Func<int, bool> Install(JsRuntime runtime, Document document, SessionHistory history)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(history);
        var realm = runtime.Realm;
        HistoryBindings.Install(realm);
        realm.GlobalObject.DefineOwnProperty("history",
            PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, history), writable: true, enumerable: true, configurable: true));
        return delta =>
        {
            if (NavigationBindings.For(document) is not { } navigation)
            {
                return false;
            }

            var handled = false;
            navigation.Run(() => handled = navigation.TraverseBy(delta, UserInvolvement.BrowserUI));
            return handled;
        };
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

    /// <summary>Fire <c>popstate</c> at the realm's Window with the current entry's classic state.</summary>
    internal static void FirePopState(JsRealm realm, SessionHistory history)
    {
        var target = EventTargetBinding.ResolveHost(JsValue.Object(realm.GlobalObject));
        target?.DispatchEvent(new PopStateEvent("popstate")
        {
            IsTrusted = true,
            State = HistoryState(realm, history, IdlInterfaces.Wrap(realm, history).AsObject),
        });
    }

    // HTML "delta traverse": a delta of zero reloads. Script cannot load another document, so a
    // reload or a traversal to another document stops after the navigate event.
    private static partial JsValue HistoryGo(JsRealm realm, SessionHistory self, JsObject wrapper, int delta)
    {
        var navigation = Navigation(wrapper);
        navigation.Run(() =>
        {
            if (delta == 0)
            {
                navigation.Reload(UserInvolvement.None, null, null);
            }
            else
            {
                navigation.TraverseBy(delta, UserInvolvement.None);
            }
        });
        return JsValue.Undefined;
    }

    private static partial JsValue HistoryBack(JsRealm realm, SessionHistory self, JsObject wrapper) => HistoryGo(realm, self, wrapper, -1);

    private static partial JsValue HistoryForward(JsRealm realm, SessionHistory self, JsObject wrapper) => HistoryGo(realm, self, wrapper, 1);

    private static partial JsValue HistoryPushState(JsRealm realm, SessionHistory self, JsObject wrapper, JsValue data, string unused, string? url) =>
        Mutate(realm, self, wrapper, data, url, replace: false);

    private static partial JsValue HistoryReplaceState(JsRealm realm, SessionHistory self, JsObject wrapper, JsValue data, string unused, string? url) =>
        Mutate(realm, self, wrapper, data, url, replace: true);

    // HTML "shared history push/replace state steps".
    private static JsValue Mutate(JsRealm realm, SessionHistory history, JsObject wrapper, JsValue data, string? url, bool replace)
    {
        var serialized = StructuredClone.Serialize(realm, data);
        var navigation = Navigation(wrapper);
        // A URL parses against the document base URL; none keeps the document's URL.
        var resolved = string.IsNullOrEmpty(url)
            ? history.Reload()
            : navigation.Document.ResolveUrl(url)?.ToString()
                ?? throw DomExceptionBinding.Throw(realm, "SecurityError", $"'{url}' is not a valid URL.");
        if (!history.CanRewriteUrl(resolved))
        {
            throw DomExceptionBinding.Throw(realm, "SecurityError", "History cannot rewrite this URL.");
        }

        navigation.Run(() => navigation.PushOrReplaceState(resolved, serialized, replace));
        return JsValue.Undefined;
    }

    // The navigation API of the Window whose history the wrapper is.
    private static NavigationContext Navigation(JsObject wrapper) =>
        NavigationBindings.For(WindowBinding.AssociatedDocument(((IdlInterfaces.PlatformObject)wrapper).Realm))
            ?? throw new InvalidOperationException("The Window has no navigation API.");
}
