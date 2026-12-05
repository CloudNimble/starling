// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Net.Http.Cookies;
using Starling.Url;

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
        /// <summary>HTML <c>document.cookie</c>. A cookie-averse document reads the empty
        /// string and ignores writes. Any other document whose origin is opaque, which only a
        /// sandbox gives an http(s) document, throws <c>SecurityError</c>.</summary>
        public string Cookie
        {
            get
            {
                if (!Jars.TryGetValue(document, out var jar) || CookieUrl(document) is not { } url)
                {
                    return "";
                }

                ThrowIfOpaque(document);
                return jar.BuildNonHttpCookieString(url);
            }
            set
            {
                if (Jars.TryGetValue(document, out var jar) && CookieUrl(document) is { } url)
                {
                    ThrowIfOpaque(document);
                    jar.StoreFromNonHttpApi(url, value);
                }
            }
        }
    }

    private static void ThrowIfOpaque(Document document)
    {
        if (document.SandboxedOrigin is not null)
        {
            throw DomException.Create("SecurityError", "The document is sandboxed and lacks the 'allow-same-origin' flag.");
        }
    }

    // A document whose URL is not http(s), such as file:, data: or about:blank, has an
    // origin that cookies cannot be keyed to.
    private static Url.Url? CookieUrl(Document document) =>
        DocumentAddress.For(document) is { } address
        && UrlParser.Parse(address.CurrentUrl) is { IsOk: true, Value: { } url }
        && (url.IsHttp || url.IsHttps) ? url : null;
}
