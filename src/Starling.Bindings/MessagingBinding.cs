// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom.Events;
using Starling.Js.Runtime;
using Value = Starling.Js.Hosting.SerializedValue;

namespace Starling.Bindings;

/// <summary>Host event behind a <c>MessageEvent</c> wrapper.</summary>
internal sealed class MessageEventHost(string type, EventInit init, JsObject ports) : Event(type, init)
{
    public JsValue Data { get; init; } = JsValue.Null;
    public string Origin { get; init; } = "";
    public string LastEventId { get; init; } = "";
    public JsValue Source { get; init; } = JsValue.Null;

    /// <summary>The frozen array that <c>ports</c> returns on every read.</summary>
    public JsObject Ports { get; } = ports;
}

/// <summary>One end of a message channel (HTML §9.4.3).</summary>
internal sealed class MessagePortHost : EventTarget
{
    public MessagePortHost? Entangled { get; set; }

    /// <summary>True once the port message queue is enabled by <c>start()</c>
    /// or by setting <c>onmessage</c>.</summary>
    public bool Enabled { get; set; }

    /// <summary>True after <c>close()</c> or after the port was transferred.</summary>
    public bool Closed { get; set; }

    public Queue<(Value Data, JsObject[] Ports)> Pending { get; } = new();
}

/// <summary>
/// HTML §9.4 same-window messaging: <c>MessageEvent</c>, <c>MessageChannel</c>,
/// <c>MessagePort</c> and <c>window.postMessage</c>. Messages are structured
/// clones delivered as tasks on a per-realm queue that the script session pumps.
/// </summary>
internal static class MessagingBinding
{
    private sealed class RealmState(JsObject messageEventPrototype, JsObject portPrototype)
    {
        public JsObject MessageEventPrototype { get; } = messageEventPrototype;
        public JsObject PortPrototype { get; } = portPrototype;

        /// <summary>The task queue, or null when no session pumps this realm.</summary>
        public Queue<Action>? Tasks { get; set; }
    }

    private static readonly ConditionalWeakTable<JsRealm, RealmState> States = [];
    private static readonly ConditionalWeakTable<JsObject, JsObject[]> ChannelPorts = [];

    /// <summary>Define <c>MessageEvent</c> and the <c>MessagePort</c> interface.</summary>
    public static void InstallMessageEvent(JsRealm realm, JsObject eventPrototype)
    {
        var proto = new JsObject(eventPrototype);
        ErrorReporting.Getter<MessageEventHost>(realm, proto, "MessageEvent", "data", e => e.Data);
        ErrorReporting.Getter<MessageEventHost>(realm, proto, "MessageEvent", "origin", e => JsValue.String(e.Origin));
        ErrorReporting.Getter<MessageEventHost>(realm, proto, "MessageEvent", "lastEventId", e => JsValue.String(e.LastEventId));
        ErrorReporting.Getter<MessageEventHost>(realm, proto, "MessageEvent", "source", e => e.Source);
        ErrorReporting.Getter<MessageEventHost>(realm, proto, "MessageEvent", "ports", e => JsValue.Object(e.Ports));
        EventTargetBinding.DefineSubtypeCtor(realm, proto, "MessageEvent", (type, init) =>
        {
            var source = Member(init, "source");
            if (!source.IsUndefined && !source.IsNull && !(source.IsObject && ReferenceEquals(source.AsObject, realm.GlobalObject))
                && EventTargetBinding.ResolveHost(source) is not MessagePortHost)
            {
                throw new JsThrow(realm.NewTypeError("MessageEvent: 'source' is not a Window or MessagePort"));
            }

            var ports = Member(init, "ports");
            var list = ports.IsUndefined ? [] : Iterate(realm, ports).ConvertAll(port =>
                EventTargetBinding.ResolveHost(port) is MessagePortHost
                    ? port.AsObject
                    : throw new JsThrow(realm.NewTypeError("MessageEvent: 'ports' contains a value that is not a MessagePort")));
            var data = Member(init, "data");
            return new MessageEventHost(type, EventTargetBinding.ReadInit(init), FrozenArray(realm, [.. list]))
            {
                Data = data.IsUndefined ? JsValue.Null : data,
                Origin = ErrorReporting.InitString(init, "origin"),
                LastEventId = ErrorReporting.InitString(init, "lastEventId"),
                Source = source.IsUndefined ? JsValue.Null : source,
            };
        });

        var portProto = new JsObject(realm.EventTargetPrototype ?? realm.ObjectPrototype);
        EventTargetBinding.DefineMethod(realm, portProto, "postMessage", (thisV, args) =>
        {
            var self = Port(realm, thisV);
            var (data, ports) = Serialize(realm, Arg(args, 0), ReadTransfer(realm, Arg(args, 1)), self);
            if (self.Entangled is { } target)
            {
                target.Pending.Enqueue((data, ports));
                if (target.Enabled)
                {
                    QueueDelivery(realm, target);
                }
            }

            return JsValue.Undefined;
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, portProto, "start", (thisV, _) =>
        {
            Start(realm, Port(realm, thisV));
            return JsValue.Undefined;
        }, length: 0);
        EventTargetBinding.DefineMethod(realm, portProto, "close", (thisV, _) =>
        {
            var self = Port(realm, thisV);
            self.Closed = true;
            if (self.Entangled is { } other)
            {
                other.Entangled = null;
                self.Entangled = null;
            }

            return JsValue.Undefined;
        }, length: 0);

        // Setting onmessage enables the port message queue (HTML §9.4.3).
        EventTargetBinding.DefineEventHandlerAccessor(realm, portProto, "message", reflectWindow: false);
        var handler = portProto.GetOwnPropertyDescriptor("onmessage")!.Value;
        EventTargetBinding.DefineAccessor(realm, portProto, "onmessage",
            (thisV, args) => AbstractOperations.Call(realm.ActiveVm, JsValue.Object(handler.Getter!), thisV, args),
            (thisV, args) =>
            {
                AbstractOperations.Call(realm.ActiveVm, JsValue.Object(handler.Setter!), thisV, args);
                if (EventTargetBinding.ResolveHost(thisV) is MessagePortHost port)
                {
                    Start(realm, port);
                }

                return JsValue.Undefined;
            });
        EventTargetBinding.DefineEventHandlerAccessor(realm, portProto, "messageerror", reflectWindow: false);
        DefineInterface(realm, "MessagePort", portProto, new JsNativeFunction(realm, "MessagePort", 0,
            (_, _) => throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false));

        States.AddOrUpdate(realm, new RealmState(proto, portProto));
    }

    /// <summary>Give the realm a task queue and define <c>MessageChannel</c>
    /// and <c>window.postMessage</c>. The session drains the queue with
    /// <see cref="RunPendingTasks"/>.</summary>
    public static void Install(JsRuntime runtime)
    {
        var realm = runtime.Realm;
        if (!States.TryGetValue(realm, out var state))
        {
            return;
        }

        state.Tasks = new Queue<Action>();

        var channelProto = new JsObject(realm.ObjectPrototype);
        foreach (var (name, index) in new[] { ("port1", 0), ("port2", 1) })
        {
            EventTargetBinding.DefineAccessor(realm, channelProto, name, (thisV, _) =>
                thisV.IsObject && ChannelPorts.TryGetValue(thisV.AsObject, out var ports)
                    ? JsValue.Object(ports[index])
                    : throw new JsThrow(realm.NewTypeError($"'get {name}' called on an object that is not a valid instance of MessageChannel.")));
        }

        DefineInterface(realm, "MessageChannel", channelProto, new JsNativeFunction(realm, "MessageChannel", 0, (newTarget, _) =>
        {
            var first = new MessagePortHost();
            var second = new MessagePortHost { Entangled = first };
            first.Entangled = second;
            var channel = new JsObject(IdlInterfaces.NewTargetPrototype(realm, newTarget, "MessageChannel", channelProto));
            ChannelPorts.Add(channel, [NewPort(state, first), NewPort(state, second)]);
            return JsValue.Object(channel);
        }, isConstructor: true));

        // HTML §9.4.1 window.postMessage(message, targetOrigin, transfer) and
        // window.postMessage(message, options), within this window only.
        EventTargetBinding.DefineMethod(realm, realm.GlobalObject, "postMessage", (_, args) =>
        {
            var second = Arg(args, 1);
            string targetOrigin;
            JsValue transfer;
            if (second.IsUndefined || (second.IsObject && !AbstractOperations.IsCallable(second)))
            {
                var origin = Member(second, "targetOrigin");
                targetOrigin = origin.IsUndefined ? "/" : JsValue.ToStringValue(origin);
                transfer = Member(second, "transfer");
            }
            else
            {
                targetOrigin = IdlMarshal.ToDomString(realm, second);
                transfer = Arg(args, 2);
            }

            var own = OriginOf(WindowBinding.UrlFor(realm, WindowBinding.AssociatedDocument(realm)));
            string? required = null;
            if (targetOrigin == "/")
            {
                required = own;
            }
            else if (targetOrigin != "*")
            {
                required = Uri.TryCreate(targetOrigin, UriKind.Absolute, out var parsedTarget)
                    ? OriginOf(parsedTarget.AbsoluteUri)
                    : throw DomExceptionBinding.Throw(realm, "SyntaxError", $"Invalid target origin '{targetOrigin}'.");
            }

            var (data, ports) = Serialize(realm, Arg(args, 0), ReadTransfer(realm, transfer), source: null);
            if (required is not null && required != own)
            {
                return JsValue.Undefined;
            }

            QueueTask(realm, () => ErrorReporting.DispatchAtGlobal(realm,
                new MessageEventHost("message", default, FrozenArray(realm, ports))
                {
                    Data = StructuredClone.Deserialize(realm, data),
                    Origin = own,
                    Source = JsValue.Object(realm.GlobalObject),
                }, state.MessageEventPrototype));
            return JsValue.Undefined;
        }, length: 1);
    }

    /// <summary>Queue a task for the session to run, or return false when no
    /// session pumps this realm.</summary>
    public static bool TryQueueTask(JsRealm realm, Action task)
    {
        if (States.TryGetValue(realm, out var state) && state.Tasks is { } tasks)
        {
            tasks.Enqueue(task);
            return true;
        }

        return false;
    }

    /// <summary>Fire a trusted <c>MessageEvent</c> that carries no ports at
    /// <paramref name="target"/>.</summary>
    public static void DispatchMessage(JsRealm realm, EventTarget target, string type, JsValue data, string origin, string lastEventId)
    {
        if (!States.TryGetValue(realm, out var state))
        {
            return;
        }

        var ev = new MessageEventHost(type, default, FrozenArray(realm, []))
        {
            Data = data,
            Origin = origin,
            LastEventId = lastEventId,
            IsTrusted = true,
        };
        EventTargetBinding.Track(new JsEventWrapper(state.MessageEventPrototype, ev));
        target.DispatchEvent(ev);
    }

    /// <summary>True when a session pumps the realm's task queue.</summary>
    public static bool HasTaskQueue(JsRealm realm) => States.TryGetValue(realm, out var state) && state.Tasks is not null;

    public static bool HasPendingTasks(JsRealm realm) =>
        States.TryGetValue(realm, out var state) && state.Tasks is { Count: > 0 };

    /// <summary>Run the tasks queued before this call, each followed by a
    /// microtask checkpoint. Tasks they queue run on the next call.</summary>
    public static void RunPendingTasks(JsRuntime runtime)
    {
        if (!States.TryGetValue(runtime.Realm, out var state) || state.Tasks is not { } tasks)
        {
            return;
        }

        for (var count = tasks.Count; count > 0 && tasks.TryDequeue(out var task); count--)
        {
            runtime.WithActiveVm(task);
        }
    }

    private static void QueueTask(JsRealm realm, Action task)
    {
        if (!TryQueueTask(realm, task))
        {
            ErrorReporting.RunWithVm(realm, task);
        }
    }

    private static void Start(JsRealm realm, MessagePortHost port)
    {
        if (port.Enabled)
        {
            return;
        }

        port.Enabled = true;
        for (var i = 0; i < port.Pending.Count; i++)
        {
            QueueDelivery(realm, port);
        }
    }

    private static void QueueDelivery(JsRealm realm, MessagePortHost port) => QueueTask(realm, () =>
    {
        if (port.Closed || !port.Enabled || !port.Pending.TryDequeue(out var message)
            || !States.TryGetValue(realm, out var state))
        {
            return;
        }

        var ev = new MessageEventHost("message", default, FrozenArray(realm, message.Ports))
        {
            Data = StructuredClone.Deserialize(realm, message.Data),
        };
        EventTargetBinding.Track(new JsEventWrapper(state.MessageEventPrototype, ev));
        port.DispatchEvent(ev);
    });

    /// <summary>StructuredSerializeWithTransfer for a transfer list of ports
    /// only. Each transferred port is replaced by a new port that takes over
    /// its entanglement and queued messages.</summary>
    private static (Value Data, JsObject[] Ports) Serialize(JsRealm realm, JsValue message, List<JsValue> transfer, MessagePortHost? source)
    {
        var hosts = new List<MessagePortHost>(transfer.Count);
        foreach (var item in transfer)
        {
            if (EventTargetBinding.ResolveHost(item) is not MessagePortHost port)
            {
                throw DomExceptionBinding.Throw(realm, "DataCloneError", "Only MessagePort objects can be transferred.");
            }

            if (ReferenceEquals(port, source) || port.Closed || hosts.Contains(port))
            {
                throw DomExceptionBinding.Throw(realm, "DataCloneError", "The MessagePort cannot be transferred.");
            }

            hosts.Add(port);
        }

        var data = StructuredClone.Serialize(realm, message);
        var state = States.TryGetValue(realm, out var s) ? s : throw new InvalidOperationException("MessagePort is not installed.");
        var ports = new JsObject[hosts.Count];
        for (var i = 0; i < hosts.Count; i++)
        {
            var old = hosts[i];
            var moved = new MessagePortHost { Entangled = old.Entangled };
            if (old.Entangled is { } peer)
            {
                peer.Entangled = moved;
            }

            while (old.Pending.TryDequeue(out var pending))
            {
                moved.Pending.Enqueue(pending);
            }

            old.Entangled = null;
            old.Closed = true;
            ports[i] = NewPort(state, moved);
        }

        return (data, ports);
    }

    private static List<JsValue> ReadTransfer(JsRealm realm, JsValue transfer) =>
        transfer.IsUndefined ? [] : Iterate(realm, transfer);

    private static List<JsValue> Iterate(JsRealm realm, JsValue iterable)
    {
        var items = new List<JsValue>();
        var vm = realm.ActiveVm;
        var iterator = AbstractOperations.GetIterator(realm, vm, iterable);
        while (AbstractOperations.IteratorStep(realm, vm, ref iterator) is { } step)
        {
            items.Add(AbstractOperations.IteratorValue(vm, step));
        }

        return items;
    }

    private static JsObject NewPort(RealmState state, MessagePortHost host)
    {
        var wrapper = new JsObject(state.PortPrototype);
        EventTargetBinding.BindWrapper(wrapper, host);
        return wrapper;
    }

    private static MessagePortHost Port(JsRealm realm, JsValue thisV) =>
        EventTargetBinding.ResolveHost(thisV) as MessagePortHost
            ?? throw new JsThrow(realm.NewTypeError("Illegal invocation: receiver is not a MessagePort"));

    private static JsArray FrozenArray(JsRealm realm, JsObject[] items)
    {
        var array = new JsArray(realm, Array.ConvertAll(items, JsValue.Object));
        foreach (var key in new List<JsPropertyKey>(array.OwnPropertyKeys))
        {
            var d = array.GetOwnPropertyDescriptor(key)!.Value;
            array.DefineOwnProperty(key, PropertyDescriptor.Data(d.Value, writable: false, enumerable: d.Enumerable, configurable: false));
        }

        array.PreventExtensions();
        return array;
    }

    /// <summary>The ASCII serialization of a URL's origin: "null" for an
    /// opaque origin.</summary>
    private static string OriginOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? $"{uri.Scheme}://{uri.Authority}" : "null";

    private static void DefineInterface(JsRealm realm, string name, JsObject proto, JsNativeFunction ctor)
    {
        ctor.DefineOwnProperty("prototype", PropertyDescriptor.Data(JsValue.Object(proto), writable: false, enumerable: false, configurable: false));
        proto.DefineOwnProperty("constructor", PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty(name, PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));
    }

    private static JsValue Arg(JsValue[] args, int index) => args.Length > index ? args[index] : JsValue.Undefined;

    private static JsValue Member(JsValue dictionary, string key) =>
        dictionary.IsObject ? dictionary.AsObject.Get(key) : JsValue.Undefined;
}
