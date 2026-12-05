using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

public static class StorageBinding
{
    /// <summary>Install <c>localStorage</c> and <c>sessionStorage</c> on the
    /// realm. Changes other windows make to either area fire <c>storage</c> at
    /// this window while <paramref name="document"/> is its active document.
    /// Idempotent.</summary>
    public static void Install(JsRuntime runtime, Document document, StorageArea localStore, StorageArea sessionStore)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(document);
        var realm = runtime.Realm;
        if (realm.GlobalObject.HasOwn("localStorage"))
        {
            return;
        }

        StorageBindings.Install(realm);

        var local = View(realm, document, localStore);
        var session = View(realm, document, sessionStore);
        realm.GlobalObject.DefineOwnProperty("localStorage",
            PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, local), writable: true, enumerable: true, configurable: true));
        realm.GlobalObject.DefineOwnProperty("sessionStorage",
            PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, session), writable: true, enumerable: true, configurable: true));
    }

    private static WindowStorage View(JsRealm realm, Document document, StorageArea area)
    {
        WindowStorage? view = null;
        view = new WindowStorage(area, () => WindowBinding.UrlFor(realm, document), change => Queue(realm, document, view!, change));
        return view;
    }

    // HTML §12.2.1 "broadcast": a task on the DOM manipulation task source of
    // each receiving window whose document is fully active.
    private static void Queue(JsRealm realm, Document document, WindowStorage view, StorageChange change)
    {
        void Fire()
        {
            if (!ReferenceEquals(WindowBinding.ActiveRealm(document), realm) || document.WindowTarget is not { } window)
            {
                return;
            }

            var storage = StorageEvent.Create("storage", default, change.Key, change.OldValue, change.NewValue, change.Url, view);
            storage.IsTrusted = true;
            window.DispatchEvent(storage);
        }

        if (WindowEventLoop.For(realm) is { } loop)
        {
            loop.Post(Fire);
        }
        else
        {
            realm.Microtasks.Enqueue(Fire);
        }
    }
}
