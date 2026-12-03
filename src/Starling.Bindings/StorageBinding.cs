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
        IdlInterfaces.RegisterWrapper<StorageArea>(realm, (prototype, store) => new JsStorage(realm, prototype, store));

        realm.GlobalObject.DefineOwnProperty("localStorage",
            PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, localStore), writable: true, enumerable: true, configurable: true));
        realm.GlobalObject.DefineOwnProperty("sessionStorage",
            PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, sessionStore), writable: true, enumerable: true, configurable: true));
    }

}

/// <summary>JS-side <c>Storage</c> exotic object. String property access is
/// routed through the underlying <see cref="StorageArea"/> except for the
/// reserved interface names (<c>length</c>, <c>getItem</c>, …) which fall
/// through to the prototype.</summary>
internal sealed class JsStorage : IdlInterfaces.PlatformObject
{
    public StorageArea Store { get; }

    public JsStorage(JsRealm realm, JsObject proto, StorageArea store) : base(realm, proto, store)
    {
        Store = store;
    }

    public override JsValue Get(string name)
    {
        if (Prototype?.Has(name) == true)
        {
            return base.Get(name);
        }

        return Store.TryGet(name, out var v) ? JsValue.String(v) : base.Get(name);
    }

    public override void Set(string name, JsValue value)
    {
        if (Prototype?.Has(name) == true)
        {
            base.Set(name, value);
            return;
        }
        Store.Set(name, JsValue.ToStringValue(value));
    }

    // AbstractOperations.Set falls through to DefineOwnProperty when no own
    // property exists yet, so first-write bracket access lands here. Route
    // data writes to the named-setter store; accessor descriptors and
    // interface names go to the prototype/own slot path.
    public override bool DefineOwnProperty(string name, PropertyDescriptor desc)
    {
        if (Prototype?.Has(name) == true || desc.IsAccessor)
        {
            return base.DefineOwnProperty(name, desc);
        }

        Store.Set(name, JsValue.ToStringValue(desc.Value));
        return true;
    }

    public override PropertyDescriptor? GetOwnPropertyDescriptor(string name)
    {
        if (Prototype?.Has(name) != true && Store.TryGet(name, out var v))
        {
            return PropertyDescriptor.Data(JsValue.String(v), writable: true, enumerable: true, configurable: true);
        }

        return base.GetOwnPropertyDescriptor(name);
    }

    public override bool Has(string name)
    {
        if (Store.TryGet(name, out _))
        {
            return true;
        }

        return base.Has(name);
    }

    public override bool HasOwn(string name)
    {
        if (Store.TryGet(name, out _))
        {
            return true;
        }

        return base.HasOwn(name);
    }

    public override bool Delete(string name)
    {
        if (Store.Remove(name))
        {
            return true;
        }

        return base.Delete(name);
    }

    public override IEnumerable<string> EnumerableKeys() => Store.Keys;

    public override IEnumerable<string> Keys => Store.Keys.Concat(base.Keys);
}
