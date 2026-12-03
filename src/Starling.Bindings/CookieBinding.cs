// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;
using Starling.Net.Http.Cookies;

namespace Starling.Bindings;

public static class CookieBinding
{
    public static void Install(JsRuntime runtime, Document document, CookieJar? jar)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(document);
        var prototype = runtime.Realm.DocumentPrototype ?? throw new InvalidOperationException("NodeBindings.Install must run before CookieBinding.Install");
        DocumentCookies.Bind(document, jar);
        if (!prototype.HasOwn("cookie"))
        {
            WindowServicesBindings.InstallCookie(runtime.Realm);
        }
    }
}

internal static partial class WindowServicesBindings
{
    // Unlike a group installed once per realm, a host can reinstall a deleted cookie descriptor.
    internal static void InstallCookie(JsRealm realm) => InstallDocument(realm);
}
