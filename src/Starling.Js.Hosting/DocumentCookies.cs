// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Net.Http.Cookies;

namespace Starling.Js.Hosting;

public static class DocumentCookies
{
    private static readonly ConditionalWeakTable<Document, CookieJar> Jars = [];

    public static void Bind(Document document, CookieJar? jar)
    {
        if (jar is not null)
        {
            Jars.AddOrUpdate(document, jar);
        }
    }

    extension(Document document)
    {
        public string Cookie
        {
            get => Jars.TryGetValue(document, out var jar) && DocumentAddress.For(document)?.ParsedInitialUrl is { } url ? jar.BuildCookieHeader(url) : "";
            set
            {
                if (!string.IsNullOrEmpty(value) && Jars.TryGetValue(document, out var jar) && DocumentAddress.For(document)?.ParsedInitialUrl is { } url)
                {
                    jar.StoreFromHeaders(url, [value]);
                }
            }
        }
    }
}
