// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Hosting;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class WebLocksBindings
{
    // Web Locks §3.3 request(): Web IDL turns every failure into a rejected promise.
    private static partial JsValue LockManagerRequest(JsRealm realm, LockManager self, JsValue[] args)
    {
        var promise = new JsPromise(realm.PromisePrototype);
        try
        {
            Request(realm, self, args, promise);
        }
        catch (JsThrow ex)
        {
            PromiseCtor.Reject(realm, promise, ex.Value);
        }

        return JsValue.Object(promise);
    }

    private static void Request(JsRealm realm, LockManager self, JsValue[] args, JsPromise promise)
    {
        var name = IdlMarshal.ToDomString(realm, args[0]);
        var options = args.Length > 2 ? IdlMarshal.ToDictionary(realm, args[1], "LockOptions") : null;
        var callback = args.Length > 2 ? args[2] : args[1];
        var ifAvailable = JsValue.ToBoolean(IdlMarshal.DictionaryMember(realm, options, "ifAvailable"));
        var mode = Mode(realm, IdlMarshal.DictionaryMember(realm, options, "mode"));
        var signal = Signal(realm, IdlMarshal.DictionaryMember(realm, options, "signal"));
        var steal = JsValue.ToBoolean(IdlMarshal.DictionaryMember(realm, options, "steal"));
        if (!AbstractOperations.IsCallable(callback))
        {
            throw new JsThrow(realm.NewTypeError("The callback provided as parameter 2 is not a function."));
        }

        if (self.Closed)
        {
            throw DomExceptionBinding.Throw(realm, "InvalidStateError", "The document is not fully active.");
        }

        if (self.Origin is null)
        {
            throw DomExceptionBinding.Throw(realm, "SecurityError", "An opaque origin has no lock manager.");
        }

        if (name.StartsWith('-'))
        {
            throw DomExceptionBinding.Throw(realm, "NotSupportedError", "Lock names starting with '-' are reserved.");
        }

        if (steal && ifAvailable)
        {
            throw DomExceptionBinding.Throw(realm, "NotSupportedError", "steal and ifAvailable cannot be combined.");
        }

        if (steal && mode != LockMode.Exclusive)
        {
            throw DomExceptionBinding.Throw(realm, "NotSupportedError", "steal requires the exclusive mode.");
        }

        if (signal is not null && (steal || ifAvailable))
        {
            throw DomExceptionBinding.Throw(realm, "NotSupportedError", "signal cannot be combined with steal or ifAvailable.");
        }

        if (signal is { Aborted: true })
        {
            throw new JsThrow(signal.Reason);
        }

        var loop = WindowEventLoop.For(realm);
        void Queue(Action task)
        {
            if (loop is not null)
            {
                loop.Post(task);
            }
            else
            {
                realm.Microtasks.Enqueue(task);
            }
        }

        var request = new LockRequest(name, mode, self.ClientId,
            held => Queue(() => Granted(realm, self, held, callback, promise)),
            () => Queue(() => PromiseCtor.Reject(realm, promise, DomExceptionBinding.Make(realm, "AbortError", "The lock was stolen."))));
        if (self.Request(request, steal, ifAvailable) == LockRequestOutcome.NotAvailable)
        {
            Queue(() => Settle(realm, promise, () => Invoke(realm, callback, JsValue.Null)));
            return;
        }

        signal?.OnAbort(reason =>
        {
            if (self.Abort(request))
            {
                PromiseCtor.Reject(realm, promise, reason);
            }
        });
    }

    // Web Locks "process the lock request queue", the part that runs on the
    // requester's event loop: the lock is released once the callback's promise settles.
    private static void Granted(JsRealm realm, LockManager manager, HeldLock held, JsValue callback, JsPromise released)
    {
        if (manager.Closed)
        {
            return;
        }

        var waiting = new JsPromise(realm.PromisePrototype);
        Settle(realm, waiting, () => Invoke(realm, callback, IdlInterfaces.Wrap(realm, held)));
        var release = new JsNativeFunction(realm, "", 1, (_, _) =>
        {
            manager.Release(held);
            PromiseCtor.Resolve(realm, released, JsValue.Object(waiting));
            return JsValue.Undefined;
        }, isConstructor: false);
        PromiseCtor.PerformPromiseThen(realm, waiting, JsValue.Object(release), JsValue.Object(release));
    }

    private static JsValue Invoke(JsRealm realm, JsValue callback, JsValue argument) =>
        AbstractOperations.Call(realm.ActiveVm, callback, JsValue.Undefined, [argument]);

    private static void Settle(JsRealm realm, JsPromise promise, Func<JsValue> run)
    {
        try
        {
            PromiseCtor.Resolve(realm, promise, run());
        }
        catch (JsThrow ex)
        {
            PromiseCtor.Reject(realm, promise, ex.Value);
        }
    }

    private static LockMode Mode(JsRealm realm, JsValue value)
    {
        if (value.IsUndefined)
        {
            return LockMode.Exclusive;
        }

        return IdlMarshal.ToDomString(realm, value) switch
        {
            "exclusive" => LockMode.Exclusive,
            "shared" => LockMode.Shared,
            var other => throw new JsThrow(realm.NewTypeError($"The provided value '{other}' is not a valid enum value of type LockMode.")),
        };
    }

    private static AbortSignalObject? Signal(JsRealm realm, JsValue value) =>
        value.IsUndefined ? null
            : value.IsObject && value.AsObject is AbortSignalObject signal ? signal
            : throw new JsThrow(realm.NewTypeError("Failed to read the 'signal' property from 'LockOptions': The value is not of type 'AbortSignal'."));

    // Web Locks §3.4 query().
    private static partial JsValue LockManagerQuery(JsRealm realm, LockManager self, JsObject wrapper)
    {
        var promise = new JsPromise(realm.PromisePrototype);
        if (self.Closed)
        {
            PromiseCtor.Reject(realm, promise, DomExceptionBinding.Make(realm, "InvalidStateError", "The document is not fully active."));
        }
        else if (self.Origin is null)
        {
            PromiseCtor.Reject(realm, promise, DomExceptionBinding.Make(realm, "SecurityError", "An opaque origin has no lock manager."));
        }
        else
        {
            var snapshot = self.Snapshot();
            var result = realm.NewOrdinaryObject();
            result.Set("held", JsValue.Object(Infos(realm, snapshot.Held)));
            result.Set("pending", JsValue.Object(Infos(realm, snapshot.Pending)));
            PromiseCtor.Resolve(realm, promise, JsValue.Object(result));
        }

        return JsValue.Object(promise);
    }

    private static JsArray Infos(JsRealm realm, IReadOnlyList<LockInfo> infos)
    {
        var array = new JsArray(realm, infos.Count);
        foreach (var info in infos)
        {
            var entry = realm.NewOrdinaryObject();
            entry.Set("name", JsValue.String(info.Name));
            entry.Set("mode", JsValue.String(info.Mode == LockMode.Shared ? "shared" : "exclusive"));
            entry.Set("clientId", JsValue.String(info.ClientId));
            array.Push(JsValue.Object(entry));
        }

        return array;
    }
}
