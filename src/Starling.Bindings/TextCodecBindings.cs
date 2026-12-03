// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Common;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class TextCodecBindings
{
    private static partial TextDecoder ConstructTextDecoder(JsRealm realm, JsValue[] args)
    {
        var label = IdlMarshal.Argument(args, 0);
        var options = IdlMarshal.Argument(args, 1);
        try
        {
            return new TextDecoder(label.IsUndefined ? "utf-8" : JsValue.ToStringValue(label),
                options.IsObject && JsValue.ToBoolean(options.AsObject.Get("fatal")),
                options.IsObject && JsValue.ToBoolean(options.AsObject.Get("ignoreBOM")));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new JsThrow(realm.NewRangeError("Unsupported TextDecoder encoding"));
        }
    }

    private static partial JsValue TextDecoderDecode(JsRealm realm, TextDecoder self, JsValue[] args)
    {
        var value = IdlMarshal.Argument(args, 0);
        try
        {
            return JsValue.String(self.Decode(value.IsUndefined ? [] : CoreWebApiBinding.BytesFromBufferSource(realm, value)));
        }
        catch (DecoderFallbackException ex)
        {
            throw new JsThrow(realm.NewTypeError(ex.Message));
        }
    }

    private static partial JsValue TextEncoderEncode(JsRealm realm, TextEncoder self, JsObject wrapper, string input) =>
        JsValue.Object(CoreWebApiBinding.NewUint8Array(realm, self.Encode(input)));

    private static partial JsValue TextEncoderEncodeInto(JsRealm realm, TextEncoder self, JsValue[] args)
    {
        var source = args.Length == 0 ? "" : JsValue.ToStringValue(args[0]);
        if (args.Length < 2 || !args[1].IsObject || args[1].AsObject is not JsTypedArray { Kind: JsTypedArrayKind.Uint8 } dest)
        {
            throw new JsThrow(realm.NewTypeError("encodeInto requires a Uint8Array destination"));
        }

        var (read, written) = self.EncodeInto(source, dest.IsOutOfBounds ? [] : dest.Buffer.GetSpan(dest.ByteOffset, dest.ByteLength));
        var result = new JsObject(realm.ObjectPrototype);
        result.DefineOwnProperty("read", PropertyDescriptor.Data(JsValue.Number(read), true, true, true));
        result.DefineOwnProperty("written", PropertyDescriptor.Data(JsValue.Number(written), true, true, true));
        return JsValue.Object(result);
    }
}
