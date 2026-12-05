// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using Starling.Net.Http;

namespace Starling.Net.Fetch;

/// <summary>The method and header classifications of the Fetch Standard
/// (§2.2.1 Methods and §2.2.2 Headers).</summary>
public static class FetchHeaderRules
{
    private static readonly FrozenSet<string> ForbiddenRequestHeaderNames = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "accept-charset", "accept-encoding", "access-control-request-headers", "access-control-request-method",
        "connection", "content-length", "cookie", "cookie2", "date", "dnt", "expect", "host", "keep-alive",
        "origin", "referer", "set-cookie", "te", "trailer", "transfer-encoding", "upgrade", "via");

    private static readonly FrozenSet<string> MethodOverrideHeaderNames = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "x-http-method", "x-http-method-override", "x-method-override");

    private static readonly FrozenSet<string> NormalizedMethods = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "DELETE", "GET", "HEAD", "OPTIONS", "POST", "PUT");

    private static readonly FrozenSet<string> SafelistedResponseHeaderNames = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "cache-control", "content-language", "content-length", "content-type", "expires", "last-modified", "pragma");

    /// <summary>The names a redirect that changes the method to GET removes.</summary>
    public static IReadOnlyList<string> RequestBodyHeaderNames { get; } =
        ["content-encoding", "content-language", "content-location", "content-type"];

    /// <summary>A forbidden method: <c>CONNECT</c>, <c>TRACE</c> or <c>TRACK</c>,
    /// in any case.</summary>
    public static bool IsForbiddenMethod(string method) =>
        method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase)
        || method.Equals("TRACE", StringComparison.OrdinalIgnoreCase)
        || method.Equals("TRACK", StringComparison.OrdinalIgnoreCase);

    /// <summary>"Normalize" a method: the six standard methods are upper-cased,
    /// any other method is kept as given.</summary>
    public static string NormalizeMethod(string method) =>
        NormalizedMethods.Contains(method) ? method.ToUpperInvariant() : method;

    /// <summary>True when <paramref name="method"/> is an HTTP token.</summary>
    public static bool IsMethod(string method)
    {
        if (method.Length == 0)
        {
            return false;
        }

        foreach (var c in method)
        {
            if (!IsTokenChar(c))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsCorsSafelistedMethod(string method) => method is "GET" or "HEAD" or "POST";

    /// <summary>True when <paramref name="text"/> matches the HTTP
    /// reason-phrase production: tabs, spaces, visible ASCII and obs-text.</summary>
    public static bool IsReasonPhrase(string text)
    {
        foreach (var c in text)
        {
            if (c != '\t' && c is < ' ' or '\x7F' or > '\xFF')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A redirect status: 301, 302, 303, 307 or 308.</summary>
    public static bool IsRedirectStatus(int status) => status is 301 or 302 or 303 or 307 or 308;

    /// <summary>A null body status: 101, 103, 204, 205 or 304.</summary>
    public static bool IsNullBodyStatus(int status) => status is 101 or 103 or 204 or 205 or 304;

    /// <summary>A forbidden request-header: the client owns it, so script cannot set it.</summary>
    public static bool IsForbiddenRequestHeader(string name, string value)
    {
        if (ForbiddenRequestHeaderNames.Contains(name)
            || name.StartsWith("proxy-", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("sec-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!MethodOverrideHeaderNames.Contains(name))
        {
            return false;
        }

        foreach (var method in SplitList(value))
        {
            if (IsForbiddenMethod(method))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsForbiddenResponseHeaderName(string name) =>
        name.Equals("set-cookie", StringComparison.OrdinalIgnoreCase)
        || name.Equals("set-cookie2", StringComparison.OrdinalIgnoreCase);

    /// <summary>A no-CORS-safelisted request-header name.</summary>
    public static bool IsNoCorsSafelistedRequestHeaderName(string name) =>
        name.Equals("accept", StringComparison.OrdinalIgnoreCase)
        || name.Equals("accept-language", StringComparison.OrdinalIgnoreCase)
        || name.Equals("content-language", StringComparison.OrdinalIgnoreCase)
        || name.Equals("content-type", StringComparison.OrdinalIgnoreCase);

    /// <summary>A no-CORS-safelisted request-header: a safelisted name whose
    /// value is CORS-safelisted.</summary>
    public static bool IsNoCorsSafelistedRequestHeader(string name, string value) =>
        IsNoCorsSafelistedRequestHeaderName(name) && IsCorsSafelistedRequestHeader(name, value);

    /// <summary>A CORS-safelisted request-header (§2.2.2).</summary>
    public static bool IsCorsSafelistedRequestHeader(string name, string value)
    {
        if (value.Length > 128)
        {
            return false;
        }

        switch (name.ToLowerInvariant())
        {
            case "accept":
                return !value.AsSpan().ContainsAny(CorsUnsafeBytes.AsSpan());
            case "accept-language":
            case "content-language":
                foreach (var c in value)
                {
                    if (!(char.IsAsciiLetterOrDigit(c) || c is ' ' or '*' or ',' or '-' or '.' or ';' or '='))
                    {
                        return false;
                    }
                }

                return true;
            case "content-type":
                if (value.AsSpan().ContainsAny(CorsUnsafeBytes.AsSpan()))
                {
                    return false;
                }

                return MimeEssence(value) is "application/x-www-form-urlencoded" or "multipart/form-data" or "text/plain";
            case "range":
                return IsSimpleRange(value);
            default:
                return false;
        }
    }

    /// <summary>The CORS-unsafe request-header names of <paramref name="headers"/>:
    /// lower-cased, sorted and without duplicates.</summary>
    public static IReadOnlyList<string> CorsUnsafeRequestHeaderNames(HttpHeaders headers)
    {
        var unsafeNames = new SortedSet<string>(StringComparer.Ordinal);
        var potentiallyUnsafe = new SortedSet<string>(StringComparer.Ordinal);
        var safelistedSize = 0;
        foreach (var (name, value) in headers)
        {
            if (!IsCorsSafelistedRequestHeader(name, value))
            {
                unsafeNames.Add(name.ToLowerInvariant());
                continue;
            }

            potentiallyUnsafe.Add(name.ToLowerInvariant());
            safelistedSize += value.Length;
        }

        if (safelistedSize > 1024)
        {
            unsafeNames.UnionWith(potentiallyUnsafe);
        }

        return [.. unsafeNames];
    }

    /// <summary>A CORS-safelisted response-header name given the names of
    /// <c>Access-Control-Expose-Headers</c>.</summary>
    public static bool IsCorsSafelistedResponseHeaderName(string name, IReadOnlyCollection<string> exposed)
    {
        if (SafelistedResponseHeaderNames.Contains(name))
        {
            return true;
        }

        foreach (var candidate in exposed)
        {
            if (candidate.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>"Extract header list values" for a comma-separated list header:
    /// every value of every field, trimmed, without empty items.</summary>
    public static List<string> ExtractListValues(HttpHeaders headers, string name)
    {
        var values = new List<string>();
        foreach (var field in headers.GetAll(name))
        {
            values.AddRange(SplitList(field));
        }

        return values;
    }

    private static IEnumerable<string> SplitList(string value)
    {
        foreach (var part in value.Split(','))
        {
            var trimmed = part.Trim(' ', '\t');
            if (trimmed.Length > 0)
            {
                yield return trimmed;
            }
        }
    }

    /// <summary>The lower-cased essence of a MIME type, or null when the value
    /// does not start with a <c>type/subtype</c> pair of tokens.</summary>
    public static string? MimeEssence(string value)
    {
        var semicolon = value.IndexOf(';', StringComparison.Ordinal);
        var essence = (semicolon < 0 ? value : value[..semicolon]).Trim(' ', '\t', '\r', '\n');
        var slash = essence.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0 || slash == essence.Length - 1)
        {
            return null;
        }

        foreach (var c in essence)
        {
            if (c != '/' && !IsTokenChar(c))
            {
                return null;
            }
        }

        return essence.IndexOf('/', slash + 1) >= 0 ? null : essence.ToLowerInvariant();
    }

    private const string CorsUnsafeBytes =
        "\"():<>?@[\\]{}\u007f\u0000\u0001\u0002\u0003\u0004\u0005\u0006\u0007\u0008\u000a\u000b\u000c\u000d\u000e\u000f"
        + "\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001a\u001b\u001c\u001d\u001e\u001f";

    private static bool IsSimpleRange(string value)
    {
        if (!value.StartsWith("bytes=", StringComparison.Ordinal))
        {
            return false;
        }

        var range = value.AsSpan(6);
        var dash = range.IndexOf('-');
        if (dash < 0)
        {
            return false;
        }

        var start = range[..dash];
        var end = range[(dash + 1)..];
        if (start.Length == 0 || !IsDigits(start) || (end.Length > 0 && !IsDigits(end)))
        {
            return false;
        }

        return end.Length == 0 || ulong.Parse(start, provider: null) <= ulong.Parse(end, provider: null);
    }

    private static bool IsDigits(ReadOnlySpan<char> value)
    {
        foreach (var c in value)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return value.Length <= 19;
    }

    private static bool IsTokenChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~';
}
