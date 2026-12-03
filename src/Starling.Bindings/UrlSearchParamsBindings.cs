// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;
using Starling.Url;

namespace Starling.Bindings;

internal static partial class UrlSearchParamsBindings
{
    private static partial Func<UrlSearchParams> ConstructURLSearchParams(JsRealm realm, JsValue[] args)
    {
        var init = IdlMarshal.Argument(args, 0);
        if (!init.IsObject)
        {
            string query = init.IsUndefined ? "" : IdlMarshal.ToUsvString(realm, init);
            return () => new UrlSearchParams(query);
        }

        var pairs = IdlStringPairs.Convert(realm, init, IdlMarshal.ToUsvString);
        return () =>
        {
            var result = new UrlSearchParams("");
            foreach (var (name, value) in pairs)
            {
                result.Append(name, value);
            }
            return result;
        };
    }
}
