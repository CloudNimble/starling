// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net.Fetch;

/// <summary>A request's mode (Fetch Standard §2.2.5).</summary>
public enum RequestMode
{
    Cors,
    SameOrigin,
    NoCors,
    Navigate,
}

/// <summary>A request's credentials mode: whether cookies are sent and stored.</summary>
public enum RequestCredentials
{
    SameOrigin,
    Omit,
    Include,
}

/// <summary>A request's cache mode. Starling has no HTTP cache, so only the
/// request headers that a mode adds reach the network.</summary>
public enum RequestCache
{
    Default,
    NoStore,
    Reload,
    NoCache,
    ForceCache,
    OnlyIfCached,
}

/// <summary>A request's redirect mode.</summary>
public enum RequestRedirect
{
    Follow,
    Error,
    Manual,
}

/// <summary>A referrer policy (Referrer Policy §3). <see cref="Unset"/> is the
/// empty string, which means the default policy.</summary>
public enum ReferrerPolicy
{
    Unset,
    NoReferrer,
    NoReferrerWhenDowngrade,
    SameOrigin,
    Origin,
    StrictOrigin,
    OriginWhenCrossOrigin,
    StrictOriginWhenCrossOrigin,
    UnsafeUrl,
}

/// <summary>A response's type (Fetch Standard §2.2.6).</summary>
public enum ResponseType
{
    Basic,
    Cors,
    Default,
    Error,
    Opaque,
    OpaqueRedirect,
}

/// <summary>The Web IDL keywords of the fetch enumerations.</summary>
public static class FetchKeywords
{
    public static string Of(RequestMode value) => value switch
    {
        RequestMode.Cors => "cors",
        RequestMode.SameOrigin => "same-origin",
        RequestMode.NoCors => "no-cors",
        RequestMode.Navigate => "navigate",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    public static string Of(RequestCredentials value) => value switch
    {
        RequestCredentials.SameOrigin => "same-origin",
        RequestCredentials.Omit => "omit",
        RequestCredentials.Include => "include",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    public static string Of(RequestCache value) => value switch
    {
        RequestCache.Default => "default",
        RequestCache.NoStore => "no-store",
        RequestCache.Reload => "reload",
        RequestCache.NoCache => "no-cache",
        RequestCache.ForceCache => "force-cache",
        RequestCache.OnlyIfCached => "only-if-cached",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    public static string Of(RequestRedirect value) => value switch
    {
        RequestRedirect.Follow => "follow",
        RequestRedirect.Error => "error",
        RequestRedirect.Manual => "manual",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    public static string Of(ReferrerPolicy value) => value switch
    {
        ReferrerPolicy.Unset => "",
        ReferrerPolicy.NoReferrer => "no-referrer",
        ReferrerPolicy.NoReferrerWhenDowngrade => "no-referrer-when-downgrade",
        ReferrerPolicy.SameOrigin => "same-origin",
        ReferrerPolicy.Origin => "origin",
        ReferrerPolicy.StrictOrigin => "strict-origin",
        ReferrerPolicy.OriginWhenCrossOrigin => "origin-when-cross-origin",
        ReferrerPolicy.StrictOriginWhenCrossOrigin => "strict-origin-when-cross-origin",
        ReferrerPolicy.UnsafeUrl => "unsafe-url",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    public static string Of(ResponseType value) => value switch
    {
        ResponseType.Basic => "basic",
        ResponseType.Cors => "cors",
        ResponseType.Default => "default",
        ResponseType.Error => "error",
        ResponseType.Opaque => "opaque",
        ResponseType.OpaqueRedirect => "opaqueredirect",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    public static bool TryParse(string keyword, out RequestMode value) => TryParse(keyword, Of, out value);

    public static bool TryParse(string keyword, out RequestCredentials value) => TryParse(keyword, Of, out value);

    public static bool TryParse(string keyword, out RequestCache value) => TryParse(keyword, Of, out value);

    public static bool TryParse(string keyword, out RequestRedirect value) => TryParse(keyword, Of, out value);

    public static bool TryParse(string keyword, out ReferrerPolicy value) => TryParse(keyword, Of, out value);

    private static bool TryParse<T>(string keyword, Func<T, string> of, out T value)
        where T : struct, Enum
    {
        foreach (var candidate in Enum.GetValues<T>())
        {
            if (of(candidate) == keyword)
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }
}

/// <summary>The states of an HTML CORS settings attribute such as <c>crossorigin</c> (HTML §2.5.4).</summary>
public enum CorsSettings
{
    /// <summary>The attribute is missing: the request is no-cors.</summary>
    NoCors,

    /// <summary>CORS, with credentials only to the same origin.</summary>
    Anonymous,

    /// <summary>CORS, with credentials to any origin.</summary>
    UseCredentials,
}

/// <summary>Reads a CORS settings attribute.</summary>
public static class CorsSettingsAttribute
{
    /// <summary>The state of an attribute value. Null means the attribute is
    /// missing. An invalid or empty value is <see cref="CorsSettings.Anonymous"/>.</summary>
    public static CorsSettings Parse(string? value) => value switch
    {
        null => CorsSettings.NoCors,
        _ when value.Equals("use-credentials", StringComparison.OrdinalIgnoreCase) => CorsSettings.UseCredentials,
        _ => CorsSettings.Anonymous,
    };
}
