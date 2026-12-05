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

        // Each opaque-origin window is its own origin.
        public object OpaqueOrigin { get; } = new();

        public List<BroadcastChannel> Open { get; } = [];
    }

    private static readonly ConditionalWeakTable<JsRealm, RealmChannels> Realms = new();

    /// <summary>Defines <c>BroadcastChannel</c> in a realm whose session runs
    /// its task queue.</summary>
    public static void Install(JsRuntime runtime, BroadcastChannelHub hub)
    {
        var realm = runtime.Realm;
        if (Realms.TryGetValue(realm, out _))
        {
            return;
        }

        Realms.Add(realm, new RealmChannels(hub));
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

    /// <summary>Closes the realm's channels when its document goes away.</summary>
    public static void Shutdown(JsRuntime runtime)
    {
        if (!Realms.TryGetValue(runtime.Realm, out var channels))
        {
            return;
        }

        foreach (var channel in channels.Open.ToArray())
        {
            channel.Close();
        }

        channels.Open.Clear();
    }

    internal static RealmChannels Channels(JsRealm realm) =>
        Realms.TryGetValue(realm, out var channels) ? channels : throw new InvalidOperationException("BroadcastChannel is not installed.");

    // HTML §9.5 "message delivery": a task on the destination's event loop.
    // Another session may post from its own thread, so the task crosses through
    // the thread-safe microtask queue.
    internal static void Deliver(JsRealm realm, StrongBox<BroadcastChannel?> box, SerializedValue message, string origin) =>
        realm.Microtasks.Enqueue(() =>
        {
            void Run()
            {
                if (box.Value is not { Closed: false } channel)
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

            if (!MessagingBinding.TryQueueTask(realm, Run))
            {
                Run();
            }
        });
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
            var origin = WebSocketBinding.DocumentOrigin(realm, WindowBinding.AssociatedDocument(realm));
            object key = origin == "null" ? channels.OpaqueOrigin : origin;
            var box = new StrongBox<BroadcastChannel?>();
            var channel = channels.Hub.Open(key, origin, name, (message, from) => BroadcastChannelBinding.Deliver(realm, box, message, from));
            box.Value = channel;
            channels.Open.Add(channel);
            return channel;
        };
    }

    private static partial JsValue BroadcastChannelPostMessage(JsRealm realm, BroadcastChannel self, JsObject wrapper, JsValue message)
    {
        if (self.Closed)
        {
            throw DomExceptionBinding.Throw(realm, "InvalidStateError", "BroadcastChannel.postMessage: the channel is closed.");
        }

        self.PostMessage(StructuredClone.Serialize(realm, message));
        return JsValue.Undefined;
    }
}
