// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;

namespace Starling.Url;

/// <summary>
/// The component getters and setters of URL §6.1, which <c>URL</c> and the
/// HTML hyperlink element utilities share. A setter returns the changed URL,
/// or null when the standard leaves the URL unchanged.
/// </summary>
/// <remarks>
/// A setter re-parses a serialization with the new component in place of the
/// basic URL parser's state override.
/// </remarks>
public static class UrlComponents
{
    /// <summary>The ASCII serialization of the URL's origin. An opaque origin is <c>null</c>.</summary>
    public static string Origin(Url url)
    {
        if (url.Scheme == "blob")
        {
            return UrlParser.Parse(url.Path) is { IsOk: true } inner && inner.Value.Scheme is "http" or "https"
                ? Origin(inner.Value)
                : "null";
        }

        return url.Scheme is "http" or "https" or "ws" or "wss" or "ftp" ? $"{url.Scheme}://{Host(url)}" : "null";
    }

    public static string Protocol(Url url) => url.Scheme + ":";

    public static string Host(Url url) => url.Host is null ? ""
        : url.Port is { } port ? url.Host + ":" + port.ToString(CultureInfo.InvariantCulture) : url.Host;

    public static string Port(Url url) => url.Port?.ToString(CultureInfo.InvariantCulture) ?? "";

    public static string Search(Url url) => string.IsNullOrEmpty(url.Query) ? "" : "?" + url.Query;

    public static string Hash(Url url) => string.IsNullOrEmpty(url.Fragment) ? "" : "#" + url.Fragment;

    /// <summary>Whether the URL has an opaque path, such as <c>mailto:a@b</c>.</summary>
    public static bool HasOpaquePath(Url url) => url.Host is null && !url.IsFile && !url.Path.StartsWith('/');

    public static Url? SetProtocol(Url url, string value)
    {
        int colon = value.IndexOf(':');
        string scheme = (colon < 0 ? value : value[..colon]).ToLowerInvariant();
        if (!IsScheme(scheme) || scheme == url.Scheme)
        {
            return null;
        }

        bool special = SpecialSchemes.IsSpecial(scheme);
        if (special != url.IsSpecial
            || (scheme == "file" && (!string.IsNullOrEmpty(url.Username) || !string.IsNullOrEmpty(url.Password) || url.Port is not null))
            || (url.IsFile && string.IsNullOrEmpty(url.Host)))
        {
            return null;
        }

        return url with { Scheme = scheme, Port = url.Port == SpecialSchemes.DefaultPort(scheme) ? null : url.Port };
    }

    public static Url? SetUsername(Url url, string value) =>
        CannotHaveCredentials(url) ? null : url with { Username = Encode(value, Percent.Set.Userinfo) };

    public static Url? SetPassword(Url url, string value) =>
        CannotHaveCredentials(url) ? null : url with { Password = Encode(value, Percent.Set.Userinfo) };

    /// <summary>Sets the host and, after a colon, the port.</summary>
    public static Url? SetHost(Url url, string value) => SetHostCore(url, value, withPort: true);

    public static Url? SetHostname(Url url, string value) => SetHostCore(url, value, withPort: false);

    public static Url? SetPort(Url url, string value)
    {
        if (CannotHaveCredentials(url))
        {
            return null;
        }

        if (value.Length == 0)
        {
            return url with { Port = null };
        }

        int digits = 0;
        while (digits < value.Length && char.IsAsciiDigit(value[digits]))
        {
            digits++;
        }

        if (digits == 0 || !int.TryParse(value.AsSpan(0, digits), NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port > 0xFFFF)
        {
            return null;
        }

        return url with { Port = port == url.DefaultPort ? null : port };
    }

    public static Url? SetPathname(Url url, string value)
    {
        if (HasOpaquePath(url))
        {
            return null;
        }

        string path = value.Replace("?", "%3F", StringComparison.Ordinal).Replace("#", "%23", StringComparison.Ordinal);
        bool rooted = path.StartsWith('/') || (url.IsSpecial && path.StartsWith('\\'));
        string prefix = (url with { Path = "", Query = null, Fragment = null }).ToString();
        return Reparse(prefix + (rooted ? "" : "/") + path) is { } parsed ? url with { Path = parsed.Path } : null;
    }

    public static Url? SetSearch(Url url, string value)
    {
        if (value.Length == 0)
        {
            return url with { Query = null };
        }

        string query = (value[0] == '?' ? value[1..] : value).Replace("#", "%23", StringComparison.Ordinal);
        string prefix = (url with { Query = null, Fragment = null }).ToString();
        return Reparse(prefix + "?" + query) is { } parsed ? url with { Query = parsed.Query ?? "" } : null;
    }

    public static Url? SetHash(Url url, string value)
    {
        if (value.Length == 0)
        {
            return url with { Fragment = null };
        }

        string fragment = value[0] == '#' ? value[1..] : value;
        string prefix = (url with { Fragment = null }).ToString();
        return Reparse(prefix + "#" + fragment) is { } parsed ? url with { Fragment = parsed.Fragment ?? "" } : null;
    }

    private static Url? SetHostCore(Url url, string value, bool withPort)
    {
        if (HasOpaquePath(url))
        {
            return null;
        }

        int end = 0;
        while (end < value.Length && value[end] is not ('/' or '?' or '#') && !(url.IsSpecial && value[end] == '\\'))
        {
            end++;
        }

        string authority = value[..end];
        int colon = authority.StartsWith('[') ? authority.IndexOf(':', Math.Max(authority.IndexOf(']'), 0)) : authority.IndexOf(':');
        if (colon >= 0 && !withPort)
        {
            return null;
        }

        string host = colon < 0 ? authority : authority[..colon];
        if ((host.Length == 0 && url.IsSpecial) || host.Contains('@'))
        {
            return null;
        }

        string port = colon < 0 ? "" : authority[(colon + 1)..];
        int portDigits = 0;
        while (portDigits < port.Length && char.IsAsciiDigit(port[portDigits]))
        {
            portDigits++;
        }

        string candidate = $"{url.Scheme}://{host}{(portDigits > 0 ? ":" + port[..portDigits] : "")}/";
        if (Reparse(candidate) is not { } parsed)
        {
            return null;
        }

        return url with { Host = parsed.Host, Port = portDigits > 0 ? parsed.Port : url.Port };
    }

    private static bool CannotHaveCredentials(Url url) => string.IsNullOrEmpty(url.Host) || url.IsFile;

    private static bool IsScheme(string value)
    {
        if (value.Length == 0 || !char.IsAsciiLetter(value[0]))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    private static string Encode(string value, Percent.Set set)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            Percent.AppendEncoded(sb, rune.Value, set);
        }

        return sb.ToString();
    }

    private static Url? Reparse(string serialized) =>
        UrlParser.Parse(serialized) is { IsOk: true } result ? result.Value : null;
}
