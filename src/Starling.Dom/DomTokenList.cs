using System.Collections;

namespace Starling.Dom;

public sealed class DomTokenList : IReadOnlyList<string>
{
    // Returns null when the associated attribute is absent.
    private readonly Func<string?> _getValue;
    private readonly Action<string> _setValue;

    // Parse cache. Selector matching calls Contains for every class selector ×
    // element × ancestor walk, and reparsing the attribute on each access was a
    // measured allocation hotspot (~40% of a github.com load's churn). Key the
    // cache on the raw attribute string: as long as the cached list is the
    // parse of _cachedRaw and is never mutated afterwards, returning it when
    // _getValue() matches is always correct — no invalidation hooks needed.
    private string? _cachedRaw;
    private List<string>? _cachedTokens;

    internal DomTokenList(Func<string?> getValue, Action<string> setValue)
    {
        _getValue = getValue;
        _setValue = setValue;
    }

    /// <summary>The attribute's supported tokens in ASCII lowercase, or null
    /// when the attribute defines none.</summary>
    public IReadOnlySet<string>? SupportedTokens { get; init; }

    /// <summary>DOM <c>supports()</c>: whether the lowercased token is supported.
    /// Throws <see cref="InvalidOperationException"/> when the attribute defines
    /// no supported tokens.</summary>
    public bool Supports(string token) => SupportedTokens is { } supported
        ? supported.Contains(token.ToLowerInvariant())
        : throw new InvalidOperationException("The attribute defines no supported tokens.");

    public int Count => Tokens.Count;

    public string this[int index] => Tokens[index];

    public string Value
    {
        get => _getValue() ?? string.Empty; set => _setValue(value);
    }
    public string? ItemAt(int index) => (uint)index < (uint)Count ? this[index] : null;
    public bool HasToken(string token) => IndexOfOrdinal(Tokens, token) >= 0;

    /// <summary>DOM §7.1 toggle: removes a present token unless
    /// <paramref name="force"/> is true, adds an absent one unless it is false,
    /// and returns whether the token is now present. Writes the attribute only
    /// when the token set changes.</summary>
    public bool Toggle(string token, bool? force)
    {
        ValidateWebToken(token);
        var tokens = Tokens;
        if (IndexOfOrdinal(tokens, token) >= 0)
        {
            if (force == true)
            {
                return true;
            }

            RunUpdateSteps(Without(tokens, [token]));
            return false;
        }

        if (force == false)
        {
            return false;
        }

        RunUpdateSteps(With(tokens, [token]));
        return true;
    }

    /// <summary>DOM §7.1 add: appends the absent tokens and always
    /// re-serializes the attribute, which normalizes its whitespace and
    /// duplicates.</summary>
    public void AddTokens(string[] tokens)
    {
        foreach (var token in tokens)
        {
            ValidateWebToken(token);
        }

        RunUpdateSteps(With(Tokens, tokens));
    }

    /// <summary>DOM §7.1 remove: drops the given tokens and always
    /// re-serializes the attribute.</summary>
    public void RemoveTokens(string[] tokens)
    {
        foreach (var token in tokens)
        {
            ValidateWebToken(token);
        }

        RunUpdateSteps(Without(Tokens, tokens));
    }

    public bool ReplaceTokens(string oldToken, string newToken)
    {
        ArgumentNullException.ThrowIfNull(oldToken);
        ArgumentNullException.ThrowIfNull(newToken);

        // An empty token in either argument outranks whitespace in the other.
        if (oldToken.Length == 0 || newToken.Length == 0)
        {
            throw DomException.Create("SyntaxError", "The token must not be empty.");
        }

        ValidateWebToken(oldToken);
        ValidateWebToken(newToken);
        return Replace(oldToken, newToken);
    }

    public bool Contains(string token)
    {
        ValidateToken(token);
        return IndexOfOrdinal(Tokens, token) >= 0;
    }

    public void Add(string token)
    {
        ValidateToken(token);
        RunUpdateSteps(With(Tokens, [token]));
    }

    /// <summary>Removes <paramref name="token"/> and returns whether it was
    /// present.</summary>
    public bool Remove(string token)
    {
        ValidateToken(token);
        var tokens = Tokens;
        var present = IndexOfOrdinal(tokens, token) >= 0;
        RunUpdateSteps(Without(tokens, [token]));
        return present;
    }

    /// <summary>DOM §7.1 replace: swap <paramref name="oldToken"/> for
    /// <paramref name="newToken"/> in a single attribute write (one mutation),
    /// returning false without writing when oldToken is absent.</summary>
    public bool Replace(string oldToken, string newToken)
    {
        ValidateToken(oldToken);
        ValidateToken(newToken);
        var tokens = Tokens; // already an ordered set (deduplicated)
        var idx = IndexOfOrdinal(tokens, oldToken);
        if (idx < 0)
        {
            return false;
        }

        // Re-dedupe in case newToken was already present elsewhere.
        var updated = new List<string>(tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = i == idx ? newToken : tokens[i];
            if (IndexOfOrdinal(updated, t) < 0)
            {
                updated.Add(t);
            }
        }

        Write(updated);
        return true;
    }

    // A struct enumerator, so selector indexing can walk an element's classes
    // without allocating.
    public List<string>.Enumerator GetEnumerator() => Tokens.GetEnumerator();

    IEnumerator<string> IEnumerable<string>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // DOM §7.1 — a DOMTokenList exposes its attribute as an *ordered set*: the
    // whitespace-split tokens with duplicates removed (first occurrence wins),
    // so classList of class="a a b" has length 2. `value` still returns the raw
    // attribute; only the indexed/iterated token set is deduplicated.
    private List<string> Tokens
    {
        get
        {
            var raw = _getValue() ?? string.Empty;
            if (_cachedTokens is not null && string.Equals(raw, _cachedRaw, StringComparison.Ordinal))
            {
                return _cachedTokens;
            }

            var split = raw.Split(AsciiWhitespace, StringSplitOptions.RemoveEmptyEntries);
            var tokens = new List<string>(split.Length);
            foreach (var t in split)
            {
                if (IndexOfOrdinal(tokens, t) < 0)
                {
                    tokens.Add(t);
                }
            }

            _cachedRaw = raw;
            _cachedTokens = tokens;
            return tokens;
        }
    }

    private static readonly char[] AsciiWhitespace = [' ', '\t', '\n', '\f', '\r'];

    private static List<string> With(List<string> tokens, string[] added)
    {
        var updated = new List<string>(tokens.Count + added.Length);
        updated.AddRange(tokens);
        foreach (var token in added)
        {
            if (IndexOfOrdinal(updated, token) < 0)
            {
                updated.Add(token);
            }
        }

        return updated;
    }

    private static List<string> Without(List<string> tokens, string[] removed)
    {
        var updated = new List<string>(tokens.Count);
        foreach (var token in tokens)
        {
            if (Array.IndexOf(removed, token) < 0)
            {
                updated.Add(token);
            }
        }

        return updated;
    }

    /// <summary>DOM §7.1 update steps: an absent attribute stays absent while
    /// the token set is empty; otherwise the set is serialized into it.</summary>
    private void RunUpdateSteps(List<string> tokens)
    {
        if (tokens.Count == 0 && _getValue() is null)
        {
            return;
        }

        Write(tokens);
    }

    /// <summary>Serializes <paramref name="tokens"/> into the attribute and
    /// caches the pair. <paramref name="tokens"/> must be a fresh, deduplicated
    /// list (never the cached one) because the cached list must stay immutable.
    /// If a _setValue hook rewrites the attribute, the raw-string key simply
    /// stops matching and the next access reparses.</summary>
    private void Write(List<string> tokens)
    {
        var raw = string.Join(' ', tokens);
        _setValue(raw);
        _cachedRaw = raw;
        _cachedTokens = tokens;
    }

    private static int IndexOfOrdinal(List<string> tokens, string token)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (string.Equals(tokens[i], token, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static void ValidateToken(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        foreach (var c in token)
        {
            if (char.IsWhiteSpace(c))
            {
                throw new ArgumentException("A DOM token cannot contain whitespace.", nameof(token));
            }
        }
    }

    private static void ValidateWebToken(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (token.Length == 0)
        {
            throw DomException.Create("SyntaxError", "The token must not be empty.");
        }
        if (token.AsSpan().ContainsAny(" \t\r\n\f"))
        {
            throw DomException.Create("InvalidCharacterError", "The token contains HTML space characters.");
        }
    }
}
