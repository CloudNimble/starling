// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;
using Starling.Net.Http;

namespace Starling.Bindings;

internal static partial class HeadersBindings
{
    private static partial Func<HttpHeaders> ConstructHeaders(JsRealm realm, JsValue[] args) => Prepare(realm, IdlMarshal.Argument(args, 0));

    internal static Func<HttpHeaders> Prepare(JsRealm realm, JsValue init)
    {
        var pairs = Convert(realm, init);
        return () =>
        {
            var headers = new HttpHeaders();
            Fill(realm, headers, pairs);
            return headers;
        };
    }

    /// <summary>Converts a <c>HeadersInit</c>; undefined gives no pairs.</summary>
    internal static IReadOnlyList<KeyValuePair<string, string>> Convert(JsRealm realm, JsValue init) =>
        init.IsUndefined ? [] : IdlStringPairs.Convert(realm, init, IdlMarshal.ToByteString).ToList();

    /// <summary>Fetch "fill": appends each pair under the guard of <paramref name="headers"/>.</summary>
    internal static void Fill(JsRealm realm, HttpHeaders headers, IEnumerable<KeyValuePair<string, string>> pairs)
    {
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
    }
}
