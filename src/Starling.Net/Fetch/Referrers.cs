// SPDX-License-Identifier: Apache-2.0
using System.Net;
using Starling.Net.Http;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Net.Fetch;

/// <summary>Referrer Policy §8 and the origin predicates it uses.</summary>
public static class Referrers
{
    private const int MaxReferrerLength = 4096;

    /// <summary>The default referrer policy of Starling.</summary>
    public const ReferrerPolicy DefaultPolicy = ReferrerPolicy.StrictOriginWhenCrossOrigin;

    /// <summary>"Determine request's referrer": the value of the <c>Referer</c>
    /// header, or null to send none. <paramref name="referrer"/> is the URL the
    /// request names as its referrer; null means no referrer.</summary>
    public static string? Determine(ReferrerPolicy policy, StarlingUrl? referrer, StarlingUrl currentUrl)
    {
        ArgumentNullException.ThrowIfNull(currentUrl);
        if (referrer is null || IsLocalScheme(referrer))
        {
            return null;
        }

        var referrerUrl = Strip(referrer, originOnly: false);
        var referrerOrigin = Strip(referrer, originOnly: true);
        if (referrerUrl.Length > MaxReferrerLength)
        {
            referrerUrl = referrerOrigin;
        }

        var sameOrigin = SameOrigin(UrlComponents.Origin(referrer), UrlComponents.Origin(currentUrl));
        var downgrade = IsPotentiallyTrustworthy(referrer) && !IsPotentiallyTrustworthy(currentUrl);
        return (policy == ReferrerPolicy.Unset ? DefaultPolicy : policy) switch
        {
            ReferrerPolicy.NoReferrer => null,
            ReferrerPolicy.Origin => referrerOrigin,
            ReferrerPolicy.UnsafeUrl => referrerUrl,
            ReferrerPolicy.StrictOrigin => downgrade ? null : referrerOrigin,
            ReferrerPolicy.StrictOriginWhenCrossOrigin => sameOrigin ? referrerUrl : downgrade ? null : referrerOrigin,
            ReferrerPolicy.SameOrigin => sameOrigin ? referrerUrl : null,
            ReferrerPolicy.OriginWhenCrossOrigin => sameOrigin ? referrerUrl : referrerOrigin,
            _ => downgrade ? null : referrerUrl,
        };
    }

    /// <summary>"Parse a referrer policy from a Referrer-Policy header": the
    /// last recognized token, or <see cref="ReferrerPolicy.Unset"/>.</summary>
    public static ReferrerPolicy ParseHeader(HttpHeaders headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var policy = ReferrerPolicy.Unset;
        foreach (var token in FetchHeaderRules.ExtractListValues(headers, "Referrer-Policy"))
        {
            if (FetchKeywords.TryParse(token.ToLowerInvariant(), out ReferrerPolicy parsed) && parsed != ReferrerPolicy.Unset)
            {
                policy = parsed;
            }
        }

        return policy;
    }

    /// <summary>Two serialized origins are the same origin when both are tuple
    /// origins and equal. An opaque origin serializes as <c>null</c> and is
    /// never the same as another.</summary>
    public static bool SameOrigin(string a, string b) => a != "null" && string.Equals(a, b, StringComparison.Ordinal);

    /// <summary>A potentially trustworthy URL (Secure Contexts §3.1 and §3.2).</summary>
    public static bool IsPotentiallyTrustworthy(StarlingUrl url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.Scheme == "about")
        {
            return url.Path is "blank" or "srcdoc";
        }

        if (url.Scheme is "data" or "file" or "https" or "wss")
        {
            return true;
        }

        if (url.Host is not { Length: > 0 } host)
        {
            return false;
        }

        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal))
        {
            return true;
        }

        var address = host.StartsWith('[') && host.EndsWith(']') ? host[1..^1] : host;
        return IPAddress.TryParse(address, out var ip) && IPAddress.IsLoopback(ip);
    }

    private static bool IsLocalScheme(StarlingUrl url) => url.Scheme is "about" or "blob" or "data";

    private static string Strip(StarlingUrl url, bool originOnly)
    {
        var stripped = url with { Username = null, Password = null, Fragment = null };
        if (originOnly)
        {
            stripped = stripped with { Path = "/", Query = null };
        }

        return stripped.ToString();
    }
}
