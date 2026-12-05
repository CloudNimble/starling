// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Hosting;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class StorageManagerBindings
{
    // Storage §4.3 persisted().
    private static partial JsValue StorageManagerPersisted(JsRealm realm, StorageManager self, JsObject wrapper) =>
        Settle(realm, self, () => self.Persisted);

    // Storage §4.3 persist().
    private static partial JsValue StorageManagerPersist(JsRealm realm, StorageManager self, JsObject wrapper) =>
        Settle(realm, self, self.Persist);

    private static JsValue Settle(JsRealm realm, StorageManager self, Func<bool> run)
    {
        var promise = new JsPromise(realm.PromisePrototype);
        if (self.Origin is null)
        {
            PromiseCtor.Reject(realm, promise, realm.NewTypeError("An opaque origin has no storage shelf."));
        }
        else
        {
            PromiseCtor.Resolve(realm, promise, JsValue.Boolean(run()));
        }

        return JsValue.Object(promise);
    }
}
