// SPDX-License-Identifier: Apache-2.0
using Starling.Net.Http;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Net.Fetch;

/// <summary>The referrer a client's request names, and the policy of its policy container.</summary>
/// <param name="Url">The client's URL, or null for no referrer.</param>
/// <param name="Policy">The client's referrer policy; <see cref="ReferrerPolicy.Unset"/> means the default.</param>
public sealed record FetchReferrer(StarlingUrl? Url, ReferrerPolicy Policy);

/// <summary>The referrer policy of a document's policy container. A
/// <c>&lt;meta name=referrer&gt;</c> can change it after the document opens,
/// so a fetch reads it when it starts.</summary>
public sealed class LiveReferrerPolicy(ReferrerPolicy value)
{
    /// <summary><see cref="ReferrerPolicy.Unset"/> means the default policy.</summary>
    public ReferrerPolicy Value { get; set; } = value;
}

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

        var sameOrigin = Origin.Of(referrer) == Origin.Of(currentUrl);
        var downgrade = referrer.IsPotentiallyTrustworthy && !currentUrl.IsPotentiallyTrustworthy;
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
