// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Url;

namespace Starling.Js.Hosting;

/// <summary>HTML "The Location interface" for one document. <paramref name="entryBaseUrl"/>
/// gives the base URL of the entry settings object, which relative URLs resolve against.
/// <paramref name="navigate"/> runs "Location-object navigate" with an absolute URL and
/// whether to replace the current history entry; <paramref name="reload"/> reloads the document.</summary>
public sealed class WindowLocation(Func<string> currentUrl, Func<Url.Url> entryBaseUrl, Action<string, bool> navigate, Action reload, DomStringList ancestorOrigins)
{
    private Url.Url? Parsed => UrlParser.Parse(currentUrl()) is { IsOk: true } result ? result.Value : null;

    public string Href
    {
        get => currentUrl();
        set => navigate(Resolve(value), false);
    }

    public string Origin => Parsed is { } url ? UrlComponents.SerializedOrigin(url) : "null";

    public string Protocol
    {
        get => Parsed is { } url ? UrlComponents.Protocol(url) : ":";
        set
        {
            // The basic URL parser with the scheme start state override fails unless
            // the text before the first colon is a scheme.
            int colon = value.IndexOf(':');
            if (!IsScheme(colon < 0 ? value : value[..colon]))
            {
                throw DomException.Create("SyntaxError", $"'{value}' is not a valid scheme.");
            }

            if (Parsed is { } url && (UrlComponents.SetProtocol(url, value) ?? url) is { Scheme: "http" or "https" } changed)
            {
                navigate(changed.ToString(), false);
            }
        }
    }

    public string Host
    {
        get => Parsed is { } url ? UrlComponents.Host(url) : "";
        set => Change(url => UrlComponents.HasOpaquePath(url) ? null : UrlComponents.SetHost(url, value) ?? url);
    }

    public string Hostname
    {
        get => Parsed?.Host ?? "";
        set => Change(url => UrlComponents.HasOpaquePath(url) ? null : UrlComponents.SetHostname(url, value) ?? url);
    }

    public string Port
    {
        get => Parsed is { } url ? UrlComponents.Port(url) : "";
        set => Change(url => string.IsNullOrEmpty(url.Host) || url.IsFile ? null : UrlComponents.SetPort(url, value) ?? url);
    }

    public string Pathname
    {
        get => Parsed?.Path ?? "";
        set => Change(url => UrlComponents.HasOpaquePath(url) ? null : UrlComponents.SetPathname(url, value) ?? url);
    }

    public string Search
    {
        get => Parsed is { } url ? UrlComponents.Search(url) : "";
        set => Change(url => UrlComponents.SetSearch(url, value) ?? url);
    }

    public string Hash
    {
        get => Parsed is { } url ? UrlComponents.Hash(url) : "";
        set
        {
            // An empty value still sets the fragment to the empty string, not to null.
            var input = value.StartsWith('#') ? value[1..] : value;
            if (Parsed is not { } url || UrlComponents.SetHash(url with { Fragment = null }, "#" + input) is not { } changed)
            {
                return;
            }

            changed = changed with { Fragment = changed.Fragment ?? "" };
            if (changed.Fragment != url.Fragment)
            {
                navigate(changed.ToString(), false);
            }
        }
    }

    /// <summary>Always empty for a top-level document.</summary>
    public DomStringList AncestorOrigins { get; } = ancestorOrigins;

    public void Assign(string url) => navigate(Resolve(url), false);

    public void Replace(string url) => navigate(Resolve(url), true);

    public void Reload() => reload();

    private string Resolve(string value) =>
        UrlParser.Parse(value, entryBaseUrl()) is { IsOk: true } result
            ? result.Value.ToString()
            : throw DomException.Create("SyntaxError", $"'{value}' is not a valid URL.");

    // A setter that returns null leaves the URL unchanged and does not navigate.
    private void Change(Func<Url.Url, Url.Url?> set)
    {
        if (Parsed is { } url && set(url) is { } changed)
        {
            navigate(changed.ToString(), false);
        }
    }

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
}

public sealed class DocumentAddress
{
    private static readonly ConditionalWeakTable<Document, DocumentAddress> Addresses = [];
    private readonly SessionHistory _history;
    private readonly Document _document;
    private readonly Url.Origin? _creatorOrigin;
    private readonly Func<Url.Origin?> _frameOrigin;

    private DocumentAddress(Document document, SessionHistory history, Url.Origin? creatorOrigin, Func<Url.Origin?> frameOrigin)
    {
        _document = document;
        _history = history;
        _creatorOrigin = creatorOrigin;
        _frameOrigin = frameOrigin;
        InitialUrl = history.Reload();
        ParsedInitialUrl = UrlParser.Parse(InitialUrl) is { IsOk: true } result ? result.Value : null;
    }

    public string InitialUrl
    {
        get;
    }
    public Url.Url? ParsedInitialUrl
    {
        get;
    }
    public string CurrentUrl => _history.Reload();

    private string? _parsedCurrentText;
    private Url.Url? _parsedCurrent;

    /// <summary>The current URL, parsed. Null when it does not parse.</summary>
    public Url.Url? ParsedCurrentUrl
    {
        get
        {
            var current = CurrentUrl;
            if (!string.Equals(current, _parsedCurrentText, StringComparison.Ordinal))
            {
                _parsedCurrent = UrlParser.Parse(current) is { IsOk: true } result ? result.Value : null;
                _parsedCurrentText = current;
            }

            return _parsedCurrent;
        }
    }

    /// <summary>The serialized effective domain of the document's origin: the host of
    /// its URL. Null when the origin is opaque.</summary>
    public string? EffectiveDomain => _document.SandboxedOrigin is null && _creatorOrigin is null
        && ParsedInitialUrl is { IsSpecial: true, IsFile: false, Host: { } host } ? host : null;

    /// <summary>HTML §7.1.1 serialization of the document's origin: scheme, host and
    /// non-default port, or "null" when the origin is opaque.</summary>
    public string Origin => _document.SandboxedOrigin is not null ? "null"
        : _creatorOrigin is { } creator ? creator.Serialize()
        : _frameOrigin() is { } frame ? frame.Serialize()
        : ParsedInitialUrl is { } url ? UrlComponents.SerializedOrigin(url) : "null";

    /// <summary>Records the address of <paramref name="document"/>. <paramref name="creatorOrigin"/> is the origin
    /// an about:blank or javascript: result document took from its creator, or null when the URL gives it.
    /// <paramref name="frameOrigin"/> gives a frame document's origin at each read, so an about:blank or
    /// about:srcdoc frame follows its container; it returns null for a top-level document.</summary>
    public static DocumentAddress Attach(Document document, SessionHistory history, Url.Origin? creatorOrigin, Func<Url.Origin?> frameOrigin)
    {
        var address = new DocumentAddress(document, history, creatorOrigin, frameOrigin);
        Addresses.AddOrUpdate(document, address);
        return address;
    }

    public static DocumentAddress? For(Document document) => Addresses.TryGetValue(document, out var address) ? address : null;
}
