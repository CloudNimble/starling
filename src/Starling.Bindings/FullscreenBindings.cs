// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Dom.Events;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;
using Starling.Loop;

namespace Starling.Bindings;

/// <summary>
/// Fullscreen API for a user agent where fullscreen is not supported. No
/// element can become fullscreen, so every request fails and the fullscreen
/// element is always null.
/// </summary>
internal static partial class FullscreenBindings
{
    private static readonly ConditionalWeakTable<JsRealm, Host> Hosts = new();

    // Fullscreen §2 "list of pending fullscreen events" of each document.
    private static readonly ConditionalWeakTable<Document, List<(string Type, Element Element)>> PendingEvents = new();

    internal static void Install(JsRuntime runtime, WebEventLoop loop)
    {
        Hosts.AddOrUpdate(runtime.Realm, new Host(runtime, loop));
        Install(runtime.Realm);
        foreach (var name in new[] { "Element", "Document" })
        {
            var prototype = IdlInterfaces.ExistingPrototype(runtime.Realm, name);
            EventTargetBinding.DefineEventHandlerAccessor(runtime.Realm, prototype, "fullscreenchange", reflectWindow: false);
            EventTargetBinding.DefineEventHandlerAccessor(runtime.Realm, prototype, "fullscreenerror", reflectWindow: false);
        }
    }

    // Fullscreen §3: true only when fullscreen is supported.
    private static partial JsValue DocumentFullscreenEnabled(JsRealm realm, Document self, JsObject wrapper) => JsValue.False;

    // Fullscreen §3: false when the fullscreen element is null.
    private static partial JsValue DocumentFullscreen(JsRealm realm, Document self, JsObject wrapper) => JsValue.False;

    private static partial JsValue DocumentFullscreenElement(JsRealm realm, Document self, JsObject wrapper) => JsValue.Null;

    private static partial JsValue ShadowRootFullscreenElement(JsRealm realm, ShadowRoot self, JsObject wrapper) => JsValue.Null;

    /// <summary>Fullscreen §3 <c>requestFullscreen()</c> steps. Fullscreen is not
    /// supported, so step 5 sets error. Step 10 then queues a
    /// <c>fullscreenerror</c> and rejects with a TypeError.</summary>
    private static partial JsValue ElementRequestFullscreen(JsRealm realm, Element self, JsValue[] args)
    {
        // Web IDL §3.7.4: an operation that returns a promise reports a
        // conversion error as a rejection.
        try
        {
            ToFullscreenOptions(realm, IdlMarshal.Argument(args, 0));
        }
        catch (JsThrow thrown)
        {
            return Rejected(realm, thrown.Value);
        }

        var pendingDoc = self.OwnerDocument;
        if (pendingDoc is null || !IsFullyActive(realm, pendingDoc))
        {
            return Rejected(realm, realm.NewTypeError("The document is not fully active."));
        }

        var pending = PendingEvents.GetOrCreateValue(pendingDoc);
        if (pending.Count == 0)
        {
            var host = Hosts.TryGetValue(realm, out var found) ? found : throw new InvalidOperationException("The realm has no event loop.");
            host.Loop.QueueRenderingStep(() => RunFullscreenSteps(host.Runtime, pendingDoc));
        }

        pending.Add(("fullscreenerror", self));
        return Rejected(realm, realm.NewTypeError("Fullscreen is not supported."));
    }

    /// <summary>Fullscreen §2 "exit fullscreen" step 2: the fullscreen element is
    /// always null, so the promise rejects with a TypeError.</summary>
    private static partial JsValue DocumentExitFullscreen(JsRealm realm, Document self, JsObject wrapper) =>
        Rejected(realm, realm.NewTypeError("The document is not in fullscreen."));

    private static JsValue Rejected(JsRealm realm, JsValue reason)
    {
        var promise = new JsPromise(realm.PromisePrototype);
        PromiseCtor.Reject(realm, promise, reason);
        return JsValue.Object(promise);
    }

    // A document is fully active when a realm in this agent holds it as the
    // document of its window.
    private static bool IsFullyActive(JsRealm realm, Document document) =>
        WindowBinding.ActiveRealm(realm, document) is not null;

    // Web IDL §3.2.17: FullscreenOptions, members in lexicographic order.
    private static void ToFullscreenOptions(JsRealm realm, JsValue value)
    {
        var options = IdlMarshal.ToDictionary(realm, value, "FullscreenOptions");
        RequireEnum(realm, IdlMarshal.DictionaryMember(realm, options, "keyboardLock"), "FullscreenKeyboardLock", "none", "browser");
        RequireEnum(realm, IdlMarshal.DictionaryMember(realm, options, "navigationUI"), "FullscreenNavigationUI", "auto", "show", "hide");
    }

    private static void RequireEnum(JsRealm realm, JsValue value, string type, params string[] allowed)
    {
        if (value.IsUndefined)
        {
            return;
        }

        var text = IdlMarshal.ToDomString(realm, value);
        if (Array.IndexOf(allowed, text) < 0)
        {
            throw new JsThrow(realm.NewTypeError($"The value '{text}' is not a valid enum value of type {type}."));
        }
    }

    // Fullscreen §2 "run the fullscreen steps" for a document.
    private static void RunFullscreenSteps(JsRuntime runtime, Document document)
    {
        if (!PendingEvents.TryGetValue(document, out var pending))
        {
            return;
        }

        var events = pending.ToArray();
        pending.Clear();
        runtime.WithActiveVm(() =>
        {
            foreach (var (type, element) in events)
            {
                EventTarget target = element.IsConnected && ReferenceEquals(element.OwnerDocument, document) ? element : document;
                var fired = new Event(type, new EventInit(Bubbles: true, Composed: true))
                {
                    IsTrusted = true,
                };
                target.DispatchEvent(fired);
            }
        });
    }

    private sealed record Host(JsRuntime Runtime, WebEventLoop Loop);
}
