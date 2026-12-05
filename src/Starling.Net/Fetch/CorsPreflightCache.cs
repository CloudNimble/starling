// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net.Fetch;

/// <summary>
/// The CORS-preflight cache of the Fetch Standard (§4.9). An entry lets a
/// method or header name skip the preflight for one origin, URL and credentials
/// mode until its max-age passes. Safe to use from any thread.
/// </summary>
/// <remarks>The standard keys an entry by network partition key and byte-serialized
/// origin, so two opaque origins never share one. Starling has no partition key,
/// so it keys by tuple origin and callers do not cache for an opaque or
/// redirect-tainted request origin.</remarks>
internal sealed class CorsPreflightCache(TimeProvider time)
{
    /// <summary>The most entries the cache keeps. Adding one more drops the
    /// entry that expires first.</summary>
    public const int Capacity = 1024;

    /// <summary>The imposed limit on <c>Access-Control-Max-Age</c>, in seconds.</summary>
    public const int MaxAgeLimitSeconds = 7200;

    private readonly Dictionary<Key, DateTimeOffset> _entries = [];
    private readonly Lock _lock = new();

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>"Method cache entry match": true for an unexpired entry of the
    /// method, or of <c>*</c> when credentials are not included.</summary>
    public bool MatchesMethod(TupleOrigin origin, string url, bool credentials, string method) =>
        Matches(new Key(origin, url, credentials, Kind.Method, method))
        || (!credentials && Matches(new Key(origin, url, credentials, Kind.Method, "*")));

    /// <summary>"Header-name cache entry match", by name in any case.</summary>
    public bool MatchesHeader(TupleOrigin origin, string url, bool credentials, string name) =>
        Matches(new Key(origin, url, credentials, Kind.Header, name.ToLowerInvariant()))
        || (!credentials && !name.Equals("authorization", StringComparison.OrdinalIgnoreCase)
            && Matches(new Key(origin, url, credentials, Kind.Header, "*")));

    public void AddMethod(TupleOrigin origin, string url, bool credentials, string method, int maxAgeSeconds) =>
        Add(new Key(origin, url, credentials, Kind.Method, method), maxAgeSeconds);

    public void AddHeader(TupleOrigin origin, string url, bool credentials, string name, int maxAgeSeconds) =>
        Add(new Key(origin, url, credentials, Kind.Header, name.ToLowerInvariant()), maxAgeSeconds);

    private bool Matches(Key key)
    {
        lock (_lock)
        {
            if (!_entries.TryGetValue(key, out var expires))
            {
                return false;
            }

            if (expires > time.GetUtcNow())
            {
                return true;
            }

            _entries.Remove(key);
            return false;
        }
    }

    private void Add(Key key, int maxAgeSeconds)
    {
        var expires = time.GetUtcNow().AddSeconds(Math.Min(maxAgeSeconds, MaxAgeLimitSeconds));
        lock (_lock)
        {
            if (!_entries.ContainsKey(key) && _entries.Count >= Capacity)
            {
                var now = time.GetUtcNow();
                foreach (var expired in _entries.Where(e => e.Value <= now).Select(e => e.Key).ToList())
                {
                    _entries.Remove(expired);
                }

                if (_entries.Count >= Capacity)
                {
                    _entries.Remove(_entries.MinBy(e => e.Value).Key);
                }
            }

            _entries[key] = expires;
        }
    }

    private enum Kind
    {
        Method,
        Header,
    }

    private readonly record struct Key(TupleOrigin Origin, string Url, bool Credentials, Kind Kind, string Name);
}

/// <summary>A request origin that is a tuple origin, the only kind the
/// preflight cache keeps entries for.</summary>
internal readonly record struct TupleOrigin
{
    private TupleOrigin(Url.Origin origin) => Origin = origin;

    public Url.Origin Origin { get; }

    /// <summary>Null for an opaque origin.</summary>
    public static TupleOrigin? From(Url.Origin origin) => origin.IsOpaque ? null : new TupleOrigin(origin);
}
