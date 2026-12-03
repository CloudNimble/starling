// SPDX-License-Identifier: Apache-2.0
using Starling.Common;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class TextCodecBindings
{
    private static partial Func<TextDecoder> ConstructTextDecoder(JsRealm realm, JsValue[] args)
    {
        var label = IdlMarshal.Argument(args, 0);
        string encoding = label.IsUndefined ? "utf-8" : IdlMarshal.ToDomString(realm, label);
        var options = IdlMarshal.ToDictionary(realm, IdlMarshal.Argument(args, 1), "TextDecoderOptions");
        bool fatal = JsValue.ToBoolean(IdlMarshal.DictionaryMember(realm, options, "fatal"));
        bool ignoreBom = JsValue.ToBoolean(IdlMarshal.DictionaryMember(realm, options, "ignoreBOM"));
        return () =>
        {
            try
            {
                return new TextDecoder(encoding, fatal, ignoreBom);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new JsThrow(realm.NewRangeError("Unsupported TextDecoder encoding"));
            }
        };
    }
}
