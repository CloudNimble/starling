using System.Globalization;
using System.Text;
using Starling.Js.Runtime;

namespace Starling.Bindings;

public static class CoreWebApiBinding
{
    public static void Install(JsRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var realm = runtime.Realm;
        if (realm.GlobalObject.GetOwnPropertyDescriptor("URL") is not null)
        {
            return;
        }

        UrlSearchParamsBindings.Install(realm);
        WebUrlBindings.Install(realm);
        WebDataBindings.Install(realm);
        TextCodecBindings.Install(realm);
        InstallBase64(realm);
        InstallStructuredClone(realm);
    }

    private static void InstallBase64(JsRealm realm)
    {
        EventTargetBinding.DefineMethod(realm, realm.GlobalObject, "btoa", (_, args) => JsValue.String(
            Common.Encoding.BinaryBase64.Encode(ArgString(args, 0)) ?? throw DomExceptionBinding.Throw(realm, "InvalidCharacterError", "String contains an invalid character")), 1);
        EventTargetBinding.DefineMethod(realm, realm.GlobalObject, "atob", (_, args) => JsValue.String(
            Common.Encoding.BinaryBase64.Decode(ArgString(args, 0)) ?? throw DomExceptionBinding.Throw(realm, "InvalidCharacterError", "The string to be decoded is not correctly encoded")), 1);
    }

    private static void InstallStructuredClone(JsRealm realm)
    {
        EventTargetBinding.DefineMethod(realm, realm.GlobalObject, "structuredClone", (_, args) =>
        {
            return StructuredClone.Deserialize(realm, StructuredClone.Serialize(realm, args.Length > 0 ? args[0] : JsValue.Undefined));
        }, 1);
    }

    internal static byte[] BytesFromBlobParts(JsRealm realm, JsValue parts)
    {
        if (!parts.IsObject)
        {
            return Array.Empty<byte>();
        }

        var obj = parts.AsObject;
        var len = LengthOf(obj);
        using var ms = new MemoryStream();
        for (var i = 0; i < len; i++)
        {
            var bytes = BlobPartBytes(realm, obj.Get(i.ToString(CultureInfo.InvariantCulture)));
            ms.Write(bytes, 0, bytes.Length);
        }
        return ms.ToArray();
    }

    private static byte[] BlobPartBytes(JsRealm realm, JsValue value)
    {
        if (value.IsObject)
        {
            if (IdlInterfaces.Unwrap<Net.WebBlob>(value) is { } blob)
            {
                return blob.Bytes.ToArray();
            }

            if (value.AsObject is JsArrayBuffer or JsTypedArray)
            {
                return BytesFromBufferSource(realm, value);
            }
        }
        return Encoding.UTF8.GetBytes(JsValue.ToStringValue(value));
    }

    internal static byte[] BytesFromBufferSource(JsRealm realm, JsValue value)
    {
        if (!value.IsObject)
        {
            throw new JsThrow(realm.NewTypeError("Expected BufferSource"));
        }

        if (value.AsObject is JsArrayBuffer ab)
        {
            return ab.GetSpan().ToArray();
        }

        if (value.AsObject is JsTypedArray ta)
        {
            return ta.Buffer.GetSpan(ta.ByteOffset, ta.ByteLength).ToArray();
        }

        throw new JsThrow(realm.NewTypeError("Expected BufferSource"));
    }

    internal static JsArrayBuffer NewArrayBuffer(JsRealm realm, ReadOnlySpan<byte> bytes)
    {
        var buffer = new JsArrayBuffer(realm.ArrayBufferPrototype, bytes.Length);
        bytes.CopyTo(buffer.GetSpan());
        return buffer;
    }

    internal static JsTypedArray NewUint8Array(JsRealm realm, byte[] bytes)
    {
        var proto = realm.GlobalObject.Get("Uint8Array").AsObject.Get("prototype").AsObject;
        var buffer = NewArrayBuffer(realm, bytes);
        return new JsTypedArray(proto, JsTypedArrayKind.Uint8, buffer, 0, bytes.Length);
    }

    private static int LengthOf(JsObject obj)
    {
        var len = obj.Get("length");
        return len.IsNumber ? Math.Max((int)len.AsNumber, 0) : 0;
    }

    private static string ArgString(JsValue[] args, int index)
        => args.Length > index ? JsValue.ToStringValue(args[index]) : "";
}
