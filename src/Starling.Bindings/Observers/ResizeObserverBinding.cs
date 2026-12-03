// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings.Observers;

public static class ResizeObserverBinding
{
    public static void Install(JsRuntime runtime, Document document)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(document);
        var realm = runtime.Realm;
        if (realm.ResizeObserverConstructor is not null)
        {
            return;
        }
        ResizeObservationBindings.Install(realm);
        realm.ResizeObserverConstructor = realm.GlobalObject.Get("ResizeObserver").AsObject;
        realm.ResizeObserverPrototype = IdlInterfaces.ExistingPrototype(realm, "ResizeObserver");
        realm.ResizeObserverEntryPrototype = new JsObject(realm.ObjectPrototype);
    }
}
