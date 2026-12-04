// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Bindings.Backend;

/// <summary>
/// The import map of one document and its resolved module set (HTML
/// "Module specifier resolution"). <see cref="Register"/> merges the JSON of
/// one <c>&lt;script type="importmap"&gt;</c> into it and
/// <see cref="Resolve"/> turns a module specifier into a URL.
/// </summary>
/// <remarks>
/// The standard sorts each specifier map in descending code unit order and
/// takes the first match. A key that equals the specifier sorts before every
/// key that is a proper prefix of it, and a longer prefix sorts before a
/// shorter one. The maps here are unordered and are probed in that order.
/// The <c>integrity</c> member is checked for its type and then dropped,
/// because module fetches do not check subresource integrity.
/// </remarks>
internal sealed class ImportMap
{
    private readonly Dictionary<string, StarlingUrl?> _imports = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, StarlingUrl?>> _scopes = new(StringComparer.Ordinal);
    private readonly HashSet<ResolvedSpecifier> _resolved = [];

    /// <summary>"Parse an import map string" then "merge existing and new
    /// import maps". Throws a <see cref="JsThrow"/> holding a SyntaxError for
    /// invalid JSON or a TypeError for a member of the wrong type. A map that
    /// throws registers none of its rules.</summary>
    public void Register(JsRealm realm, string text, StarlingUrl baseUrl)
    {
        var parsed = JsonObj.ParseText(realm, text);
        var top = AsJsonObject(parsed)
            ?? throw new JsThrow(realm.NewTypeError("The import map must be a JSON object"));

        var newImports = new Dictionary<string, StarlingUrl?>(StringComparer.Ordinal);
        if (top.GetOwnPropertyDescriptor("imports") is { } imports)
        {
            var map = AsJsonObject(imports.Value)
                ?? throw new JsThrow(realm.NewTypeError("The import map \"imports\" value must be a JSON object"));
            newImports = NormalizeSpecifierMap(map, baseUrl);
        }

        var newScopes = new Dictionary<string, Dictionary<string, StarlingUrl?>>(StringComparer.Ordinal);
        if (top.GetOwnPropertyDescriptor("scopes") is { } scopes)
        {
            var map = AsJsonObject(scopes.Value)
                ?? throw new JsThrow(realm.NewTypeError("The import map \"scopes\" value must be a JSON object"));
            foreach (var scopePrefix in map.Keys)
            {
                var scopeImports = AsJsonObject(map.Get(scopePrefix))
                    ?? throw new JsThrow(realm.NewTypeError(
                        $"The import map scope \"{scopePrefix}\" must be a JSON object"));

                var scopeUrl = UrlParser.Parse(scopePrefix, baseUrl);
                if (scopeUrl.IsOk)
                {
                    newScopes[scopeUrl.Value.ToString()] = NormalizeSpecifierMap(scopeImports, baseUrl);
                }
            }
        }

        if (top.GetOwnPropertyDescriptor("integrity") is { } integrity && AsJsonObject(integrity.Value) is null)
        {
            throw new JsThrow(realm.NewTypeError("The import map \"integrity\" value must be a JSON object"));
        }

        Merge(newImports, newScopes);
    }

    /// <summary>"Resolve a module specifier". Returns null where the standard
    /// throws a TypeError: a bare specifier that no rule maps, a rule with a
    /// null address, or a prefix match that leaves its address.</summary>
    public StarlingUrl? Resolve(string specifier, StarlingUrl baseUrl)
    {
        var serializedBaseUrl = baseUrl.ToString();
        var asUrl = ResolveUrlLikeSpecifier(specifier, baseUrl);
        var normalizedSpecifier = asUrl?.ToString() ?? specifier;

        if (!TryMatchScopes(serializedBaseUrl, normalizedSpecifier, asUrl, out var result)
            && !TryMatchImports(_imports, normalizedSpecifier, asUrl, out result))
        {
            result = asUrl;
        }

        if (result is not null)
        {
            _resolved.Add(new ResolvedSpecifier(serializedBaseUrl, normalizedSpecifier, AllowsPrefixMatch(asUrl)));
        }

        return result;
    }

    /// <summary>Tries the scopes that contain <paramref name="serializedBaseUrl"/>,
    /// most specific first. Returns false when none of them has a rule for
    /// the specifier.</summary>
    private bool TryMatchScopes(
        string serializedBaseUrl, string normalizedSpecifier, StarlingUrl? asUrl, out StarlingUrl? result)
    {
        result = null;
        if (_scopes.Count == 0)
        {
            return false;
        }

        if (_scopes.TryGetValue(serializedBaseUrl, out var exact)
            && TryMatchImports(exact, normalizedSpecifier, asUrl, out result))
        {
            return true;
        }

        var scopes = _scopes.GetAlternateLookup<ReadOnlySpan<char>>();
        var remaining = serializedBaseUrl.AsSpan();
        if (remaining.EndsWith('/'))
        {
            // The whole base URL was the exact probe above.
            remaining = remaining[..^1];
        }

        while (remaining.LastIndexOf('/') is >= 0 and var slash)
        {
            if (scopes.TryGetValue(remaining[..(slash + 1)], out var scopeImports)
                && TryMatchImports(scopeImports, normalizedSpecifier, asUrl, out result))
            {
                return true;
            }

            remaining = remaining[..slash];
        }

        return false;
    }

    /// <summary>"Resolve an imports match". Returns false when no rule matches,
    /// so the caller falls back to a less specific map. Returns true with a
    /// null <paramref name="result"/> when the matching rule blocks the
    /// specifier, which ends the resolution.</summary>
    private static bool TryMatchImports(
        Dictionary<string, StarlingUrl?> specifierMap,
        string normalizedSpecifier,
        StarlingUrl? asUrl,
        out StarlingUrl? result)
    {
        if (specifierMap.TryGetValue(normalizedSpecifier, out result))
        {
            return true;
        }

        if (specifierMap.Count == 0 || !AllowsPrefixMatch(asUrl))
        {
            return false;
        }

        var rules = specifierMap.GetAlternateLookup<ReadOnlySpan<char>>();
        var remaining = normalizedSpecifier.AsSpan();
        while (remaining.LastIndexOf('/') is >= 0 and var slash)
        {
            if (rules.TryGetValue(remaining[..(slash + 1)], out var address))
            {
                result = address is null ? null : ResolveAfterPrefix(address, normalizedSpecifier[(slash + 1)..]);
                return true;
            }

            remaining = remaining[..slash];
        }

        return false;
    }

    /// <summary>Resolves the rest of a specifier against the address of its
    /// prefix rule. Returns null when the result leaves the address, as
    /// <c>pkg/../../x</c> does.</summary>
    private static StarlingUrl? ResolveAfterPrefix(StarlingUrl address, string afterPrefix)
    {
        var parsed = UrlParser.Parse(afterPrefix, address);
        if (parsed.IsErr)
        {
            return null;
        }

        return parsed.Value.ToString().StartsWith(address.ToString(), StringComparison.Ordinal) ? parsed.Value : null;
    }

    /// <summary>"Merge existing and new import maps". A new rule does not
    /// replace an existing rule and does not change a specifier that has
    /// already resolved. Takes ownership of both arguments.</summary>
    private void Merge(
        Dictionary<string, StarlingUrl?> newImports,
        Dictionary<string, Dictionary<string, StarlingUrl?>> newScopes)
    {
        foreach (var (scopePrefix, scopeImports) in newScopes)
        {
            foreach (var record in _resolved)
            {
                if (!ScopeContains(scopePrefix, record.SerializedBaseUrl))
                {
                    continue;
                }

                foreach (var specifierKey in scopeImports.Keys)
                {
                    if (specifierKey == record.Specifier
                        || (record.AllowsPrefixMatch
                            && specifierKey.EndsWith('/')
                            && record.Specifier.StartsWith(specifierKey, StringComparison.Ordinal)))
                    {
                        scopeImports.Remove(specifierKey);
                    }
                }
            }

            if (_scopes.TryGetValue(scopePrefix, out var existing))
            {
                AddMissingRules(existing, scopeImports);
            }
            else
            {
                _scopes[scopePrefix] = scopeImports;
            }
        }

        foreach (var record in _resolved)
        {
            foreach (var specifierKey in newImports.Keys)
            {
                // The standard's step 6 compares in this direction.
                if (specifierKey.StartsWith(record.Specifier, StringComparison.Ordinal))
                {
                    newImports.Remove(specifierKey);
                }
            }
        }

        AddMissingRules(_imports, newImports);
    }

    /// <summary>"Merge module specifier maps": the existing rule wins.</summary>
    private static void AddMissingRules(Dictionary<string, StarlingUrl?> existing, Dictionary<string, StarlingUrl?> added)
    {
        foreach (var (specifierKey, address) in added)
        {
            existing.TryAdd(specifierKey, address);
        }
    }

    private static bool ScopeContains(string scopePrefix, string serializedBaseUrl) =>
        scopePrefix == serializedBaseUrl
        || (scopePrefix.EndsWith('/') && serializedBaseUrl.StartsWith(scopePrefix, StringComparison.Ordinal));

    /// <summary>"Sort and normalize a module specifier map", without the
    /// sort. A null address blocks its key: the value was not a string, was
    /// not URL-like, or lacked the trailing slash that its key has.</summary>
    private static Dictionary<string, StarlingUrl?> NormalizeSpecifierMap(JsObject original, StarlingUrl baseUrl)
    {
        var normalized = new Dictionary<string, StarlingUrl?>(StringComparer.Ordinal);
        foreach (var specifierKey in original.Keys)
        {
            if (specifierKey.Length == 0)
            {
                continue;
            }

            var normalizedKey = ResolveUrlLikeSpecifier(specifierKey, baseUrl)?.ToString() ?? specifierKey;
            var value = original.Get(specifierKey);
            var address = value.IsString ? ResolveUrlLikeSpecifier(value.AsString, baseUrl) : null;
            if (address is not null && specifierKey.EndsWith('/') && !address.ToString().EndsWith('/'))
            {
                address = null;
            }

            normalized[normalizedKey] = address;
        }

        return normalized;
    }

    /// <summary>"Resolve a URL-like module specifier": a specifier that starts
    /// with <c>/</c>, <c>./</c> or <c>../</c> resolves against
    /// <paramref name="baseUrl"/>, and any other specifier must be an absolute
    /// URL. Returns null for a bare specifier.</summary>
    private static StarlingUrl? ResolveUrlLikeSpecifier(string specifier, StarlingUrl baseUrl)
    {
        var isRelative = specifier.StartsWith('/')
            || specifier.StartsWith("./", StringComparison.Ordinal)
            || specifier.StartsWith("../", StringComparison.Ordinal);
        var parsed = isRelative ? UrlParser.Parse(specifier, baseUrl) : UrlParser.Parse(specifier);
        return parsed.IsOk ? parsed.Value : null;
    }

    /// <summary>A trailing-slash rule applies to a bare specifier and to a URL
    /// with a special scheme, not to other URLs.</summary>
    private static bool AllowsPrefixMatch(StarlingUrl? asUrl) => asUrl is null || asUrl.IsSpecial;

    /// <summary>The object behind a JSON object value, or null for an array or
    /// any other JSON value.</summary>
    private static JsObject? AsJsonObject(JsValue value) =>
        value.IsObject && !JsArray.IsArray(value) ? value.AsObject : null;

    /// <summary>A "specifier resolution record". It keeps whether the
    /// specifier takes prefix rules in place of the specifier's URL.</summary>
    private readonly record struct ResolvedSpecifier(string SerializedBaseUrl, string Specifier, bool AllowsPrefixMatch);
}
