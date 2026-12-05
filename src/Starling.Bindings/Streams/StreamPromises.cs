// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings.Streams;

/// <summary>
/// The Web IDL promise operations that the Streams Standard uses
/// (<see href="https://webidl.spec.whatwg.org/#js-promise-manipulation"/>).
/// Every promise is a %Promise% of the given realm, and no reaction
/// looks up a user-visible <c>then</c>.
/// </summary>
internal static class StreamPromises
{
    /// <summary>"A new promise".</summary>
    public static JsPromise New(JsRealm realm) => new(realm.PromisePrototype);

    /// <summary>"Resolve <paramref name="promise"/> with <paramref name="value"/>".
    /// A thenable value is adopted, as the resolve function of the promise does.</summary>
    public static void Resolve(JsRealm realm, JsPromise promise, JsValue value) => PromiseCtor.Resolve(realm, promise, value);

    /// <summary>"Reject <paramref name="promise"/> with <paramref name="reason"/>".</summary>
    public static void Reject(JsRealm realm, JsPromise promise, JsValue reason) => PromiseCtor.Reject(realm, promise, reason);

    /// <summary>"A promise resolved with": always a new promise, unlike
    /// <c>Promise.resolve</c>, which can return its argument.</summary>
    public static JsPromise ResolvedWith(JsRealm realm, JsValue value)
    {
        var promise = New(realm);
        Resolve(realm, promise, value);
        return promise;
    }

    public static JsPromise ResolvedWithUndefined(JsRealm realm) => ResolvedWith(realm, JsValue.Undefined);

    /// <summary>"A promise rejected with".</summary>
    public static JsPromise RejectedWith(JsRealm realm, JsValue reason)
    {
        var promise = New(realm);
        Reject(realm, promise, reason);
        return promise;
    }

    /// <summary>"Set <paramref name="promise"/>.[[PromiseIsHandled]] to true".</summary>
    public static void MarkAsHandled(JsPromise promise) => PromiseCtor.MarkAsHandled(promise);

    public static bool IsPending(JsPromise promise) => promise.State == PromiseState.Pending;

    /// <summary>"React to" / "upon settlement": runs one of the steps in a
    /// later microtask. The steps must not throw.</summary>
    public static void Upon(JsRealm realm, JsPromise promise, Action<JsValue>? onFulfilled, Action<JsValue>? onRejected)
    {
        var derived = PromiseCtor.PerformPromiseThen(realm, promise,
            onFulfilled is null ? JsValue.Undefined : Step(realm, value =>
            {
                onFulfilled(value);
                return JsValue.Undefined;
            }),
            onRejected is null ? JsValue.Undefined : Step(realm, reason =>
            {
                onRejected(reason);
                return JsValue.Undefined;
            }));

        // The derived promise carries only a pass-through rejection, which the
        // caller has already observed through its own steps or chose to ignore.
        MarkAsHandled(derived);
    }

    public static void UponFulfillment(JsRealm realm, JsPromise promise, Action<JsValue> onFulfilled) =>
        Upon(realm, promise, onFulfilled, null);

    public static void UponRejection(JsRealm realm, JsPromise promise, Action<JsValue> onRejected) =>
        Upon(realm, promise, null, onRejected);

    /// <summary>"The result of reacting to <paramref name="promise"/>": a new
    /// promise settled by the steps' result. A step that throws a
    /// <see cref="JsThrow"/> rejects it. A null step passes the outcome through.</summary>
    public static JsPromise Transform(JsRealm realm, JsPromise promise, Func<JsValue, JsValue>? onFulfilled, Func<JsValue, JsValue>? onRejected = null) =>
        PromiseCtor.PerformPromiseThen(realm, promise,
            onFulfilled is null ? JsValue.Undefined : Step(realm, onFulfilled),
            onRejected is null ? JsValue.Undefined : Step(realm, onRejected));

    /// <summary>The result of reacting to <paramref name="promise"/> with a
    /// fulfillment step that returns undefined.</summary>
    public static JsPromise TransformToUndefined(JsRealm realm, JsPromise promise) =>
        Transform(realm, promise, static _ => JsValue.Undefined);

    /// <summary>"Wait for all" with a list of promises: fulfills with an array of
    /// the values once all fulfill, or rejects with the first rejection.</summary>
    public static JsPromise WaitForAll(JsRealm realm, IReadOnlyList<JsPromise> promises)
    {
        var promise = New(realm);
        int total = promises.Count;
        var results = new JsValue[total];
        if (total == 0)
        {
            realm.Microtasks.Enqueue(() => Resolve(realm, promise, JsValue.Object(new JsArray(realm, results))));
            return promise;
        }

        int fulfilled = 0;
        bool rejected = false;
        for (int i = 0; i < total; i++)
        {
            int index = i;
            Upon(realm, promises[i], value =>
            {
                results[index] = value;
                fulfilled++;
                if (fulfilled == total)
                {
                    Resolve(realm, promise, JsValue.Object(new JsArray(realm, results)));
                }
            }, reason =>
            {
                if (!rejected)
                {
                    rejected = true;
                    Reject(realm, promise, reason);
                }
            });
        }

        return promise;
    }

    private static JsValue Step(JsRealm realm, Func<JsValue, JsValue> step) =>
        JsValue.Object(new JsNativeFunction(realm, "", 1, (_, args) => step(args.Length > 0 ? args[0] : JsValue.Undefined)));
}
