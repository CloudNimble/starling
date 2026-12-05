// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class HtmlDomBindings
{
    // HTML §4.8.4.3 decode(): fulfills once the current request is available,
    // and rejects with an EncodingError when it breaks or is replaced.
    private static partial JsValue HTMLImageElementDecode(JsRealm realm, Element self, JsObject wrapper)
    {
        var promise = new JsPromise(realm.PromisePrototype);
        HtmlImageElements.WhenDecoded(self, decoded =>
        {
            if (promise.State != PromiseState.Pending)
            {
                return;
            }

            if (decoded)
            {
                PromiseCtor.Resolve(realm, promise, JsValue.Undefined);
            }
            else
            {
                PromiseCtor.Reject(realm, promise, DomExceptionBinding.Make(realm, "EncodingError", "The image cannot be decoded."));
            }
        });
        return JsValue.Object(promise);
    }
}
