// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Url;

namespace Starling.Js.Hosting;

public enum LocationChange
{
    Rejected = 0,
    UnchangedFragment,
    FragmentChanged,
}

public sealed class WindowLocation(Func<string> currentUrl, Action<string> navigateFragment)
{
    public string Href => currentUrl();
    private Uri? Parsed => Uri.TryCreate(Href, UriKind.Absolute, out var uri) ? uri : null;
    public string Protocol => Parsed is { } url ? url.Scheme + ":" : "";
    public string Host => Parsed?.Authority ?? "";
    public string Hostname => Parsed?.Host ?? "";
    public string Port => Parsed is { IsDefaultPort: false } url ? url.Port.ToString(CultureInfo.InvariantCulture) : "";
    public string Pathname => Parsed?.AbsolutePath ?? "";
    public string Search => Parsed?.Query ?? "";
    public string Hash
    {
        get => Parsed?.Fragment ?? "";
        set => navigateFragment(value.Length == 0 || value[0] == '#' ? value : "#" + value);
    }
    public string Origin => Parsed is { } url ? $"{url.Scheme}://{url.Authority}" : "";
}

public sealed class DocumentAddress
{
    private static readonly ConditionalWeakTable<Document, DocumentAddress> Addresses = [];
    private readonly SessionHistory _history;

    private DocumentAddress(SessionHistory history)
    {
        _history = history;
        InitialUrl = history.Reload();
        ParsedInitialUrl = UrlParser.Parse(InitialUrl) is { IsOk: true } result ? result.Value : null;
    }

    public string InitialUrl
    {
        get;
    }
    internal Url.Url? ParsedInitialUrl
    {
        get;
    }
    public string CurrentUrl => _history.Reload();

    public static DocumentAddress Attach(Document document, SessionHistory history)
    {
        var address = new DocumentAddress(history);
        Addresses.AddOrUpdate(document, address);
        return address;
    }

    public static DocumentAddress? For(Document document) => Addresses.TryGetValue(document, out var address) ? address : null;

    public LocationChange Navigate(string currentUrl, string target, bool replace)
    {
        var next = _history.ResolveUrl(target);
        if (!Uri.TryCreate(currentUrl, UriKind.Absolute, out var from) || !Uri.TryCreate(next, UriKind.Absolute, out var to)
            || !string.Equals(from.Scheme, to.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(from.Authority, to.Authority, StringComparison.OrdinalIgnoreCase)
            || from.AbsolutePath != to.AbsolutePath || from.Query != to.Query)
        {
            return LocationChange.Rejected;
        }

        if (next != currentUrl && !_history.TryUpdateState(next, new SerializedValue.Null(), replace))
        {
            return LocationChange.Rejected;
        }

        return from.Fragment == to.Fragment ? LocationChange.UnchangedFragment : LocationChange.FragmentChanged;
    }
}
