// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;
using Starling.Net.Http;

namespace Starling.Bindings;

internal static partial class HeadersBindings
{
    private static partial Func<HttpHeaders> ConstructHeaders(JsRealm realm, JsValue[] args) => Prepare(realm, IdlMarshal.Argument(args, 0));

    internal static Func<HttpHeaders> Prepare(JsRealm realm, JsValue init)
    {
        var pairs = init.IsUndefined ? [] : IdlStringPairs.Convert(realm, init, IdlMarshal.ToByteString);
        return () =>
        {
            var headers = new HttpHeaders();
            try
            {
                foreach (var (name, value) in pairs)
                {
                    headers.Append(name, value);
                }
            }
            catch (InvalidHeaderException ex)
            {
                throw new JsThrow(realm.NewTypeError(ex.Message));
            }
            return headers;
        };
    }
}
