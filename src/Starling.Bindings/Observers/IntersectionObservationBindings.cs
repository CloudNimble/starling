// SPDX-License-Identifier: Apache-2.0
using Starling.Bindings.Observers;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class IntersectionObservationBindings
{
    private static partial Func<IntersectionObserver> ConstructIntersectionObserver(JsRealm realm, IntersectionObserverCallbackAdapter callback, JsValue options) =>
        IntersectionObserverBinding.Prepare(callback, options);
    private static partial JsValue IntersectionObserverRoot(JsRealm realm, IntersectionObserver self, JsObject wrapper) => self.Root is null ? JsValue.Null : JsValue.Object(DomWrappers.Wrap(realm, self.Root));
    private static partial JsValue IntersectionObserverThresholds(JsRealm realm, IntersectionObserver self, JsObject wrapper) => JsValue.Object(new JsArray(realm, self.Thresholds.Select(JsValue.Number).ToArray()));
    private static partial JsValue IntersectionObserverObserve(JsRealm realm, IntersectionObserver self, JsObject wrapper, Element target)
    {
        self.Observe(target);
        if (target.OwnerDocument is { } doc)
        {
            IntersectionObserverBinding.Register(doc, self);
        }
        return JsValue.Undefined;
    }
    // Host updates deliver their batch synchronously; no entries remain queued between calls.
    private static partial JsValue IntersectionObserverTakeRecords(JsRealm realm, IntersectionObserver self, JsObject wrapper) => JsValue.Object(new JsArray(realm));
}
