using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

public static class StorageBinding
{
    /// <summary>Install <c>localStorage</c> and <c>sessionStorage</c> on the
    /// realm. Idempotent.</summary>
    public static void Install(JsRuntime runtime, StorageArea localStore, StorageArea sessionStore)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var realm = runtime.Realm;
        if (realm.GlobalObject.HasOwn("localStorage"))
        {
            return;
        }

        StorageBindings.Install(realm);

        realm.GlobalObject.DefineOwnProperty("localStorage",
            PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, localStore), writable: true, enumerable: true, configurable: true));
        realm.GlobalObject.DefineOwnProperty("sessionStorage",
            PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, sessionStore), writable: true, enumerable: true, configurable: true));
    }
}
