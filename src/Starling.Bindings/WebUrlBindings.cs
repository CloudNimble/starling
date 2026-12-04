// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;
using Starling.Url;

namespace Starling.Bindings;

internal static partial class WebUrlBindings
{
    private static partial JsValue URLStaticParse(JsRealm realm, string url, string? @base) =>
        IdlInterfaces.Wrap(realm, WebUrl.TryParse(url, @base));

    private static partial JsValue URLStaticCanParse(JsRealm realm, string url, string? @base) =>
        JsValue.Boolean(WebUrl.CanParse(url, @base));
}
