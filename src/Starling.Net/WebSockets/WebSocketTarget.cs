// SPDX-License-Identifier: Apache-2.0
using Starling.Common;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Net.WebSockets;

/// <summary>A WebSocket URL and subprotocol list that passed the
/// <c>new WebSocket(url, protocols)</c> checks of the WebSockets Standard.</summary>
public sealed class WebSocketTarget
{
    private WebSocketTarget(StarlingUrl url, IReadOnlyList<string> protocols)
    {
        Url = url;
        Protocols = protocols;
    }

    /// <summary>The <c>ws</c> or <c>wss</c> URL, with no fragment.</summary>
    public StarlingUrl Url { get; }

    /// <summary>The requested subprotocols, in the caller's order.</summary>
    public IReadOnlyList<string> Protocols { get; }

    /// <summary>Runs the constructor's URL and protocol checks. The error is the
    /// message of the <c>SyntaxError</c> the constructor throws.
    /// <paramref name="baseUrl"/> is null when the document has no URL.</summary>
    public static Result<WebSocketTarget, string> Parse(string url, StarlingUrl? baseUrl, IReadOnlyList<string> protocols)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(protocols);

        var record = GetUrlRecord(url, baseUrl);
        if (record.IsErr)
        {
            return Result<WebSocketTarget, string>.Err(record.Error);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var protocol in protocols)
        {
            if (!IsToken(protocol))
            {
                return Result<WebSocketTarget, string>.Err($"The subprotocol '{protocol}' is invalid.");
            }

            // Browsers and the WPT suite treat names that differ only in case as
            // repeats, so the handshake never offers both.
            if (!seen.Add(protocol))
            {
                return Result<WebSocketTarget, string>.Err($"The subprotocol '{protocol}' is duplicated.");
            }
        }

        return Result<WebSocketTarget, string>.Ok(new WebSocketTarget(record.Value, [.. protocols]));
    }

    /// <summary>WebSockets Standard "get a URL record".</summary>
    private static Result<StarlingUrl, string> GetUrlRecord(string url, StarlingUrl? baseUrl)
    {
        var parsed = UrlParser.Parse(url, baseUrl);
        if (parsed.IsErr)
        {
            return Result<StarlingUrl, string>.Err($"The URL '{url}' is invalid.");
        }

        var record = parsed.Value;
        record = record.Scheme switch
        {
            "http" => record with { Scheme = "ws" },
            "https" => record with { Scheme = "wss" },
            _ => record,
        };

        if (record.Scheme is not ("ws" or "wss"))
        {
            return Result<StarlingUrl, string>.Err($"The URL's scheme must be 'ws', 'wss', 'http' or 'https'. '{record.Scheme}' is not allowed.");
        }

        if (record.Fragment is not null)
        {
            return Result<StarlingUrl, string>.Err($"The URL contains a fragment identifier ('#{record.Fragment}'). Fragment identifiers are not allowed in WebSocket URLs.");
        }

        return Result<StarlingUrl, string>.Ok(record);
    }

    // RFC 6455 §4.1: each subprotocol is an RFC 2616 token.
    private static bool IsToken(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (c is < '!' or > '~' or '(' or ')' or '<' or '>' or '@' or ',' or ';' or ':' or '\\' or '"' or '/' or '[' or ']' or '?' or '=' or '{' or '}')
            {
                return false;
            }
        }

        return true;
    }
}
