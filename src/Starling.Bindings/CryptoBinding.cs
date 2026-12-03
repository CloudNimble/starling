using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

public static class CryptoBinding
{
    /// <summary>Install <c>crypto</c> on the realm's global object.
    /// Idempotent — a second call is a no-op if the property already
    /// exists.</summary>
    public static void Install(JsRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var realm = runtime.Realm;
        if (realm.GlobalObject.HasOwn("crypto"))
        {
            return;
        }

        var crypto = new JsObject(realm.ObjectPrototype);
        WindowServicesBindings.InstallCrypto(realm, crypto, new WindowCrypto());
        realm.GlobalObject.DefineOwnProperty("crypto",
            PropertyDescriptor.Data(JsValue.Object(crypto), writable: true, enumerable: true, configurable: true));
    }
}

internal static partial class WindowServicesBindings
{
    private static partial JsValue CryptoGetRandomValues(JsRealm realm, WindowCrypto self, JsObject wrapper, JsValue[] args)
    {
        if (!args[0].IsObject || args[0].AsObject is not JsTypedArray ta)
        {
            throw new JsThrow(realm.NewTypeError("getRandomValues requires a TypedArray argument"));
        }

        if (ta.Kind is JsTypedArrayKind.Float32 or JsTypedArrayKind.Float64)
        {
            throw new JsThrow(realm.NewTypeError(
                $"getRandomValues: {ta.ConstructorName} is not an integer typed array"));
        }

        if (!WindowCrypto.TryFillRandomValues(ta.Buffer.GetSpan(ta.ByteOffset, ta.ByteLength)))
        {
            throw new JsThrow(realm.NewRangeError(
                $"getRandomValues: byte length {ta.ByteLength} exceeds the {WindowCrypto.MaximumRandomBytes}-byte quota"));
        }

        return args[0];
    }
}
