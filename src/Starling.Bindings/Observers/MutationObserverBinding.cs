using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings.Observers;

public static class MutationObserverBinding
{
    public static void Install(JsRuntime runtime, Document document)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(document);
        var realm = runtime.Realm;
        if (realm.MutationObserverConstructor is not null)
        {
            return;
        }

        MutationObservationBindings.Install(realm);
        realm.MutationObserverConstructor = realm.GlobalObject.Get("MutationObserver").AsObject;
        realm.MutationObserverPrototype = IdlInterfaces.ExistingPrototype(realm, "MutationObserver");
        realm.MutationRecordPrototype ??= new JsObject(realm.ObjectPrototype);
    }
}
