// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using Starling.Css.Parser;
using Starling.Css.Tokenizer;

namespace Starling.Css.Selectors;

/// <summary>What the rules around a selector declare that its parse needs.</summary>
public sealed record SelectorParseContext
{
    /// <summary>A context that declares no namespace prefix and gives
    /// <c>&amp;</c> no meaning.</summary>
    public static SelectorParseContext Default { get; } = new();

    /// <summary>CSS Namespaces 3 §3: each prefix a sheet's <c>@namespace</c>
    /// rules declare, mapped to its namespace URI. The empty key holds the
    /// default namespace. Any other prefix makes a selector invalid.</summary>
    public IReadOnlyDictionary<string, string> Namespaces { get; init; } = FrozenDictionary<string, string>.Empty;

    /// <summary>What <c>&amp;</c> stands for: the parent selectors inside a
    /// nested style rule, <c>:where(:scope)</c> inside <c>@scope</c>; null
    /// where <c>&amp;</c> is not a selector.</summary>
    public SimpleSelector? Nesting { get; init; }

    /// <summary>CSS Cascade 6 §2.5: whether an explicit <c>:scope</c>, like
    /// <c>&amp;</c>, keeps a relative selector from taking
    /// <see cref="Nesting"/> as its implied start, as in the style rules
    /// directly inside <c>@scope</c>.</summary>
    public bool ScopeAnchors { get; init; }

    /// <summary>CSS Namespaces 3 §3: the context of a sheet's top-level
    /// style rules, with the prefixes its <c>@namespace</c> rules declare.</summary>
    internal static SelectorParseContext ForRules(IReadOnlyList<CssRule> rules)
    {
        Dictionary<string, string>? namespaces = null;
        foreach (var rule in rules)
        {
            if (rule is not AtRule { Name: var name } at || !name.Equals("namespace", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? prefix = null;
            string? uri = null;
            foreach (var value in at.Prelude)
            {
                switch (value)
                {
                    case CssTokenValue { Token.Type: CssTokenType.Whitespace }:
                        break;
                    case CssTokenValue { Token: { Type: CssTokenType.Ident } ident } when prefix is null && uri is null:
                        prefix = ident.Value;
                        break;
                    case CssTokenValue { Token: { Type: CssTokenType.Url or CssTokenType.String } url } when uri is null:
                        uri = url.Value;
                        break;
                    case CssFunction { Name: var function } url when uri is null && function.Equals("url", StringComparison.OrdinalIgnoreCase)
                        && url.Values.FirstOrDefault(v => v is CssTokenValue { Token.Type: CssTokenType.String }) is CssTokenValue { Token: var text }:
                        uri = text.Value;
                        break;
                }
            }

            if (uri is not null)
            {
                (namespaces ??= new(StringComparer.Ordinal))[prefix ?? string.Empty] = uri;
            }
        }

        return namespaces is null
            ? Default
            : new SelectorParseContext { Namespaces = namespaces.ToFrozenDictionary(StringComparer.Ordinal) };
    }
}
