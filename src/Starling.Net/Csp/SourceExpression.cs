// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net.Csp;

/// <summary>A keyword-source of CSP §2.3.1, plus <c>'none'</c>.</summary>
public enum CspKeyword
{
    None = 1,
    Self,
    UnsafeInline,
    UnsafeEval,
    StrictDynamic,
    UnsafeHashes,
    ReportSample,
    UnsafeAllowRedirects,
    WasmUnsafeEval,
    TrustedTypesEval,
    ReportSha256,
    ReportSha384,
    ReportSha512,
    UnsafeWebTransportHashes,
}

/// <summary>The digest algorithm of a hash-source.</summary>
public enum CspHashAlgorithm
{
    Sha256 = 1,
    Sha384,
    Sha512,
}

/// <summary>The host-part of a host-source.</summary>
public abstract record HostPattern
{
    private HostPattern()
    {
    }

    /// <summary><c>*</c>: any domain.</summary>
    public sealed record AnyHost : HostPattern;

    /// <summary><c>*.example.com</c>. <paramref name="Suffix"/> is lower case and starts with a dot.</summary>
    public sealed record Subdomains(string Suffix) : HostPattern;

    /// <summary>One host, compared without regard to ASCII case.</summary>
    public sealed record Exact(string Host) : HostPattern;
}

/// <summary>The port-part of a host-source.</summary>
public abstract record PortPattern
{
    private PortPattern()
    {
    }

    /// <summary>No port-part: the URL's scheme's default port.</summary>
    public sealed record SchemeDefault : PortPattern;

    /// <summary><c>:*</c>.</summary>
    public sealed record AnyPort : PortPattern;

    public sealed record Number(int Port) : PortPattern;
}

/// <summary>
/// One valid source expression (CSP §2.3.1). The parser drops a token that
/// matches no production, as such a token never matches anything.
/// </summary>
public abstract record SourceExpression
{
    private SourceExpression()
    {
    }

    /// <summary>A bare <c>*</c>.</summary>
    public sealed record Wildcard : SourceExpression;

    public sealed record Keyword(CspKeyword Value) : SourceExpression;

    /// <summary>A scheme-source such as <c>https:</c>. <paramref name="Scheme"/> is lower case.</summary>
    public sealed record SchemeSource(string Scheme) : SourceExpression;

    /// <summary>A host-source. <paramref name="Scheme"/> is lower case, or null without a scheme-part.
    /// <paramref name="Path"/> is null without a path-part.</summary>
    public sealed record HostSource(string? Scheme, HostPattern Host, PortPattern Port, string? Path) : SourceExpression;

    /// <summary>A nonce-source. Nonces compare as exact strings.</summary>
    public sealed record Nonce(string Value) : SourceExpression;

    /// <summary>A hash-source. <paramref name="Base64"/> is normalized from base64url to base64.</summary>
    public sealed record Hash(CspHashAlgorithm Algorithm, string Base64) : SourceExpression;

    /// <summary>Parses one whitespace-free token, or returns null when it matches no production.</summary>
    public static SourceExpression? Parse(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (token == "*")
        {
            return new Wildcard();
        }

        if (token.Length >= 2 && token[0] == '\'' && token[^1] == '\'')
        {
            return ParseQuoted(token.AsSpan(1, token.Length - 2));
        }

        return ParseSchemeOrHost(token);
    }

    private static SourceExpression? ParseQuoted(ReadOnlySpan<char> inner)
    {
        if (inner.StartsWith("nonce-", StringComparison.OrdinalIgnoreCase))
        {
            var value = inner["nonce-".Length..];
            return IsBase64Value(value) ? new Nonce(value.ToString()) : null;
        }

        foreach (var (prefix, algorithm) in HashPrefixes)
        {
            if (inner.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var value = inner[prefix.Length..];
                return IsBase64Value(value)
                    ? new Hash(algorithm, value.ToString().Replace('-', '+').Replace('_', '/'))
                    : null;
            }
        }

        return KeywordOf(inner) is { } keyword ? new Keyword(keyword) : null;
    }

    private static readonly (string Prefix, CspHashAlgorithm Algorithm)[] HashPrefixes =
    [
        ("sha256-", CspHashAlgorithm.Sha256),
        ("sha384-", CspHashAlgorithm.Sha384),
        ("sha512-", CspHashAlgorithm.Sha512),
    ];

    private static CspKeyword? KeywordOf(ReadOnlySpan<char> name)
    {
        foreach (var (text, keyword) in Keywords)
        {
            if (name.Equals(text, StringComparison.OrdinalIgnoreCase))
            {
                return keyword;
            }
        }

        return null;
    }

    private static readonly (string Text, CspKeyword Keyword)[] Keywords =
    [
        ("none", CspKeyword.None),
        ("self", CspKeyword.Self),
        ("unsafe-inline", CspKeyword.UnsafeInline),
        ("unsafe-eval", CspKeyword.UnsafeEval),
        ("strict-dynamic", CspKeyword.StrictDynamic),
        ("unsafe-hashes", CspKeyword.UnsafeHashes),
        ("report-sample", CspKeyword.ReportSample),
        ("unsafe-allow-redirects", CspKeyword.UnsafeAllowRedirects),
        ("wasm-unsafe-eval", CspKeyword.WasmUnsafeEval),
        ("trusted-types-eval", CspKeyword.TrustedTypesEval),
        ("report-sha256", CspKeyword.ReportSha256),
        ("report-sha384", CspKeyword.ReportSha384),
        ("report-sha512", CspKeyword.ReportSha512),
        ("unsafe-webtransport-hashes", CspKeyword.UnsafeWebTransportHashes),
    ];

    // base64-value = 1*( ALPHA / DIGIT / "+" / "/" / "-" / "_" ) *2( "=" )
    private static bool IsBase64Value(ReadOnlySpan<char> value)
    {
        var end = value.Length;
        while (end > 0 && value.Length - end < 2 && value[end - 1] == '=')
        {
            end--;
        }

        if (end == 0)
        {
            return false;
        }

        foreach (var c in value[..end])
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    // scheme-source = scheme ":"
    // host-source = [ scheme-part "://" ] host-part [ ":" port-part ] [ path-part ]
    private static SourceExpression? ParseSchemeOrHost(string token)
    {
        var rest = token.AsSpan();
        string? scheme = null;
        var colon = rest.IndexOf(':');
        if (colon > 0 && IsScheme(rest[..colon]))
        {
            if (colon == rest.Length - 1)
            {
                return new SchemeSource(rest[..colon].ToString().ToLowerInvariant());
            }

            if (rest[(colon + 1)..].StartsWith("//"))
            {
                scheme = rest[..colon].ToString().ToLowerInvariant();
                rest = rest[(colon + 3)..];
            }
        }

        var hostEnd = rest.IndexOfAny(':', '/');
        var hostText = hostEnd < 0 ? rest : rest[..hostEnd];
        if (ParseHost(hostText) is not { } host)
        {
            return null;
        }

        rest = hostEnd < 0 ? [] : rest[hostEnd..];
        PortPattern port = new PortPattern.SchemeDefault();
        if (rest.Length > 0 && rest[0] == ':')
        {
            var portEnd = rest.IndexOf('/');
            var portText = portEnd < 0 ? rest[1..] : rest[1..portEnd];
            if (ParsePort(portText) is not { } parsedPort)
            {
                return null;
            }

            port = parsedPort;
            rest = portEnd < 0 ? [] : rest[portEnd..];
        }

        string? path = null;
        if (rest.Length > 0)
        {
            if (!IsPathAbsolute(rest))
            {
                return null;
            }

            path = rest.ToString();
        }

        return new HostSource(scheme, host, port, path);
    }

    // scheme = ALPHA *( ALPHA / DIGIT / "+" / "-" / "." )
    private static bool IsScheme(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !char.IsAsciiLetter(text[0]))
        {
            return false;
        }

        foreach (var c in text)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    // host-part = "*" / [ "*." ] 1*host-char *( "." 1*host-char ) [ "." ]
    private static HostPattern? ParseHost(ReadOnlySpan<char> text)
    {
        if (text is "*")
        {
            return new HostPattern.AnyHost();
        }

        var wildcard = text.StartsWith("*.");
        var labels = wildcard ? text[2..] : text;
        if (labels.Length > 0 && labels[^1] == '.')
        {
            labels = labels[..^1];
        }

        if (labels.IsEmpty)
        {
            return null;
        }

        var labelLength = 0;
        foreach (var c in labels)
        {
            if (c == '.')
            {
                if (labelLength == 0)
                {
                    return null;
                }

                labelLength = 0;
            }
            else if (char.IsAsciiLetterOrDigit(c) || c == '-')
            {
                labelLength++;
            }
            else
            {
                return null;
            }
        }

        if (labelLength == 0)
        {
            return null;
        }

        return wildcard
            ? new HostPattern.Subdomains(text[1..].ToString().ToLowerInvariant())
            : new HostPattern.Exact(text.ToString());
    }

    // port-part = 1*DIGIT / "*". A port above 65535 matches no URL, so the token is dropped.
    private static PortPattern? ParsePort(ReadOnlySpan<char> text)
    {
        if (text is "*")
        {
            return new PortPattern.AnyPort();
        }

        if (text.IsEmpty)
        {
            return null;
        }

        var port = 0;
        foreach (var c in text)
        {
            if (!char.IsAsciiDigit(c))
            {
                return null;
            }

            port = (port * 10) + (c - '0');
            if (port > 65535)
            {
                return null;
            }
        }

        return new PortPattern.Number(port);
    }

    // path-absolute = "/" [ segment-nz *( "/" segment ) ], without ";" or ",".
    private static bool IsPathAbsolute(ReadOnlySpan<char> text)
    {
        if (text[0] != '/' || text.StartsWith("//"))
        {
            return false;
        }

        for (var i = 1; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '%')
            {
                if (i + 2 >= text.Length || !char.IsAsciiHexDigit(text[i + 1]) || !char.IsAsciiHexDigit(text[i + 2]))
                {
                    return false;
                }

                i += 2;
            }
            else if (!(char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '.' or '_' or '~' or '!' or '$' or '&' or '\''
                         or '(' or ')' or '*' or '+' or '=' or ':' or '@'))
            {
                return false;
            }
        }

        return true;
    }
}
