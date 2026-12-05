// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>HTML §9.5 <c>BroadcastChannel</c>. Channels of the windows that
/// share one <see cref="BroadcastChannelHub"/> reach each other.</summary>
internal static class BroadcastChannelBinding
{
    internal sealed class RealmChannels(BroadcastChannelHub hub)
    {
        public BroadcastChannelHub Hub { get; } = hub;

        /// <summary>The serialized origin of the current document; "null" when opaque.</summary>
        public string Origin { get; set; } = "null";

        // Each opaque-origin document is its own origin.
        public object OpaqueOrigin { get; set; } = new();

        /// <summary>False once the realm's document stopped being fully active.</summary>
        public bool Active { get; set; } = true;

        public List<BroadcastChannel> Open { get; } = [];
    }

    private static readonly ConditionalWeakTable<JsRealm, RealmChannels> Realms = new();

    /// <summary>Defines <c>BroadcastChannel</c> in a window realm.</summary>
    /// <param name="runtime">The window's runtime.</param>
    /// <param name="hub">The host's hub.</param>
    /// <param name="origin">The serialized origin of the window's document, or null when it is opaque.</param>
    public static void Install(JsRuntime runtime, BroadcastChannelHub hub, string? origin)
    {
        var realm = runtime.Realm;
        if (Realms.TryGetValue(realm, out var existing))
        {
            existing.Origin = origin ?? "null";
            existing.OpaqueOrigin = new object();
            existing.Active = true;
            return;
        }

        Realms.Add(realm, new RealmChannels(hub) { Origin = origin ?? "null" });
        BroadcastChannelBindings.Install(realm);
        IdlInterfaces.RegisterWrapper<BroadcastChannel>(realm, (prototype, implementation) =>
        {
            var wrapper = new IdlInterfaces.PlatformObject(realm, prototype, implementation);
            EventTargetBinding.BindWrapper(wrapper, new InMemoryEventTarget());
            return wrapper;
        });

        // Both handler names are also Window-reflecting body handlers, which
        // the generator leaves to code on other interfaces.
        var prototype = IdlInterfaces.ExistingPrototype(realm, "BroadcastChannel");
        EventTargetBinding.DefineEventHandlerAccessor(realm, prototype, "message", reflectWindow: false);
        EventTargetBinding.DefineEventHandlerAccessor(realm, prototype, "messageerror", reflectWindow: false);
    }

    /// <summary>Takes the realm's channels out of the hub when its document
    /// stops being fully active. Channels it creates later are never eligible.</summary>
    public static void Shutdown(JsRuntime runtime)
    {
        if (!Realms.TryGetValue(runtime.Realm, out var channels))
        {
            return;
        }

        channels.Active = false;
        foreach (var channel in channels.Open)
        {
            channel.Deactivate();
        }

        channels.Open.Clear();
    }

    internal static RealmChannels Channels(JsRealm realm) =>
        Realms.TryGetValue(realm, out var channels) ? channels : throw new InvalidOperationException("BroadcastChannel is not installed.");

    // HTML §9.5 "message delivery": a task on the destination's event loop.
    // A realm that no session pumps runs it as a microtask.
    internal static void Deliver(JsRealm realm, WindowEventLoop? loop, StrongBox<BroadcastChannel?> box, SerializedValue message, string origin)
    {
        void Run()
        {
            if (box.Value is not { } channel)
            {
                return;
            }

            channel.DeliveryDone();
            if (channel.Closed || !channel.Eligible)
            {
                return;
            }

            var target = WebSocketBinding.Target(realm, channel);
            JsValue data;
            try
            {
                data = StructuredClone.Deserialize(realm, message);
            }
            catch (JsThrow)
            {
                MessagingBinding.DispatchMessage(realm, target, "messageerror", JsValue.Null, origin, "");
                return;
            }

            MessagingBinding.DispatchMessage(realm, target, "message", data, origin, "");
        }

        if (loop is not null)
        {
            loop.Post(Run);
        }
        else
        {
            realm.Microtasks.Enqueue(Run);
        }
    }
}

internal static partial class BroadcastChannelBindings
{
    private static partial Func<BroadcastChannel> ConstructBroadcastChannel(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "BroadcastChannel", "constructor");
        var name = IdlMarshal.ToDomString(realm, args[0]);
        return () =>
        {
            var channels = BroadcastChannelBinding.Channels(realm);
            channels.Open.RemoveAll(static c => c.Closed);
            var origin = channels.Origin;
            object key = origin == "null" ? channels.OpaqueOrigin : origin;
            var box = new StrongBox<BroadcastChannel?>();
            var loop = WindowEventLoop.For(realm);
            var channel = channels.Hub.Open(key, origin, name, (message, from) => BroadcastChannelBinding.Deliver(realm, loop, box, message, from));
            box.Value = channel;
            if (channels.Active)
            {
                channels.Open.Add(channel);
            }
            else
            {
                channel.Deactivate();
            }

            return channel;
        };
    }

    // HTML §9.5 postMessage(): an ineligible channel returns before the closed check.
    private static partial JsValue BroadcastChannelPostMessage(JsRealm realm, BroadcastChannel self, JsObject wrapper, JsValue message)
    {
        if (!self.Eligible)
        {
            return JsValue.Undefined;
        }

        if (self.Closed)
        {
            throw DomExceptionBinding.Throw(realm, "InvalidStateError", "BroadcastChannel.postMessage: the channel is closed.");
        }

        self.PostMessage(StructuredClone.Serialize(realm, message));
        return JsValue.Undefined;
    }
}
