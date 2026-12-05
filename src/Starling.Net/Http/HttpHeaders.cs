using System.Collections;
using Starling.Net.Fetch;

namespace Starling.Net.Http;

/// <summary>The guard of a <c>Headers</c> object (Fetch Standard §5.1). It
/// limits what <see cref="HttpHeaders.Append"/>, <see cref="HttpHeaders.Set"/>
/// and <see cref="HttpHeaders.Delete"/> may change.</summary>
public enum HeadersGuard
{
    None,
    Request,
    RequestNoCors,
    Response,
    Immutable,
}

/// <summary>
/// Order-preserving, case-insensitive HTTP header collection. A name may appear
/// multiple times (Set-Cookie, Via, etc.) — <see cref="GetFirst"/> returns the
/// first match, <see cref="GetAll"/> returns every match.
/// </summary>
/// <remarks>
/// Field-name validation follows RFC 9110 §5.1: token = 1*tchar. Field-values
/// are stored verbatim minus surrounding OWS, since the H1 parser strips that
/// before adding.
/// </remarks>
public sealed class HttpHeaders : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _items = [];
    private IReadOnlyList<KeyValuePair<string, string>>? _entries;

    public int Count => _items.Count;

    /// <summary>The guard of the script <c>Headers</c> object. Only
    /// <see cref="Append"/>, <see cref="Set"/> and <see cref="Delete"/> apply
    /// it; <see cref="Clone"/> returns a copy with no guard.</summary>
    public HeadersGuard Guard { get; set; }

    /// <summary>Fetch's sorted, combined view. Set-Cookie fields remain separate.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Entries => _entries ??= SortedEntries().AsReadOnly();

    private List<KeyValuePair<string, string>> SortedEntries()
    {
        var result = new List<KeyValuePair<string, string>>();
        foreach (var group in _items.GroupBy(kv => kv.Key.ToLowerInvariant(), StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var name = group.Key;
            if (name == "set-cookie")
            {
                result.AddRange(group.Select(kv => new KeyValuePair<string, string>(name, kv.Value)));
            }
            else
            {
                result.Add(new(name, string.Join(", ", group.Select(kv => kv.Value))));
            }
        }

        return result;
    }

    public HttpHeaders Clone()
    {
        var copy = new HttpHeaders();
        copy._items.AddRange(_items);
        return copy;
    }

    /// <summary>Fetch "append" for a <c>Headers</c> object: the guard may
    /// ignore the header, and an immutable guard throws.</summary>
    public void Append(string name, string value)
    {
        ValidateName(name);
        value = NormalizeValue(value);
        if (!GuardAllows(name, value))
        {
            return;
        }

        if (Guard == HeadersGuard.RequestNoCors)
        {
            var current = Get(name);
            if (!FetchHeaderRules.IsNoCorsSafelistedRequestHeader(name, current is null ? value : current + ", " + value))
            {
                return;
            }
        }

        Add(name, value);
        RemovePrivilegedNoCorsHeaders();
    }

    public void Delete(string name)
    {
        ValidateName(name);
        if (!GuardAllows(name, ""))
        {
            return;
        }

        if (Guard == HeadersGuard.RequestNoCors && !FetchHeaderRules.IsNoCorsSafelistedRequestHeaderName(name)
            && !name.Equals("range", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        RemoveAll(name);
        RemovePrivilegedNoCorsHeaders();
    }

    /// <summary>Fetch "validate" after the name and value checks: false when
    /// the guard ignores the change.</summary>
    private bool GuardAllows(string name, string value) => Guard switch
    {
        HeadersGuard.Immutable => throw new InvalidHeaderException("The headers are immutable."),
        HeadersGuard.Request => !FetchHeaderRules.IsForbiddenRequestHeader(name, value),
        HeadersGuard.Response => !FetchHeaderRules.IsForbiddenResponseHeaderName(name),
        _ => true,
    };

    // Range is the only privileged no-CORS request-header, and script cannot
    // add it to a no-cors request.
    private void RemovePrivilegedNoCorsHeaders()
    {
        if (Guard == HeadersGuard.RequestNoCors)
        {
            RemoveAll("range");
        }
    }

    public bool Has(string name)
    {
        ValidateName(name);
        return Contains(name);
    }

    public string? Get(string name)
    {
        ValidateName(name);
        var values = GetAll(name);
        return values.Count == 0 ? null : string.Join(", ", values);
    }

    public IReadOnlyList<string> GetSetCookie() => GetAll("set-cookie");

    private static string NormalizeValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var normalized = value.AsSpan().Trim(" \t\r\n");
        if (normalized.ContainsAny('\0', '\r', '\n'))
        {
            throw new InvalidHeaderException("Invalid HTTP header value.", nameof(value));
        }

        return normalized.Length == value.Length ? value : normalized.ToString();
    }

    public void Add(string name, string value)
    {
        ValidateName(name);
        ArgumentNullException.ThrowIfNull(value);
        _items.Add(new(name, value));
        _entries = null;
    }

    /// <summary>Fetch "set": replaces every field of <paramref name="name"/>.
    /// The guard applies as for <see cref="Append"/>.</summary>
    public void Set(string name, string value)
    {
        ValidateName(name);
        value = NormalizeValue(value);
        if (!GuardAllows(name, value))
        {
            return;
        }

        if (Guard == HeadersGuard.RequestNoCors && !FetchHeaderRules.IsNoCorsSafelistedRequestHeader(name, value))
        {
            return;
        }

        RemoveAll(name);
        _items.Add(new(name, value));
        RemovePrivilegedNoCorsHeaders();
    }

    public bool Contains(string name) => IndexOf(name) >= 0;

    public string? GetFirst(string name)
    {
        var i = IndexOf(name);
        return i < 0 ? null : _items[i].Value;
    }

    public IReadOnlyList<string> GetAll(string name)
    {
        List<string>? matches = null;
        foreach (var kv in _items)
        {
            if (NameEquals(kv.Key, name))
            {
                (matches ??= []).Add(kv.Value);
            }
        }
        return matches ?? (IReadOnlyList<string>)Array.Empty<string>();
    }

    public int RemoveAll(string name)
    {
        _entries = null;
        return _items.RemoveAll(kv => NameEquals(kv.Key, name));
    }

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private int IndexOf(string name)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (NameEquals(_items[i].Key, name))
            {
                return i;
            }
        }
        return -1;
    }

    private static bool NameEquals(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void ValidateName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new InvalidHeaderException("Header name must not be empty.", nameof(name));
        }

        foreach (var c in name)
        {
            if (!IsTokenChar(c))
            {
                throw new InvalidHeaderException($"Header name '{name}' contains an invalid character.", nameof(name));
            }
        }
    }

    // RFC 9110 §5.6.2: tchar = "!" / "#" / "$" / "%" / "&" / "'" / "*" /
    //                          "+" / "-" / "." / "^" / "_" / "`" / "|" / "~"
    //                          / DIGIT / ALPHA
    private static bool IsTokenChar(char c) =>
        c is (>= 'a' and <= 'z')
            or (>= 'A' and <= 'Z')
            or (>= '0' and <= '9')
            or '!' or '#' or '$' or '%' or '&' or '\'' or '*'
            or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~';
}

public sealed class InvalidHeaderException : ArgumentException
{
    public InvalidHeaderException() { }

    public InvalidHeaderException(string message) : base(message) { }

    public InvalidHeaderException(string message, Exception innerException) : base(message, innerException) { }

    public InvalidHeaderException(string? message, string? paramName) : base(message, paramName)
    {
    }

    public InvalidHeaderException(string? message, string? paramName, Exception? innerException) : base(message, paramName, innerException)
    {
    }
}
