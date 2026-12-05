// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Text;
using Starling.Css.Parser;
using Starling.Dom;

namespace Starling.Css.Cssom;

/// <summary>
/// A CSSOM rule list (CSSOM §6.3 CSSRuleList) owned by a style sheet or a
/// grouping rule. Style rules and grouping rules have live CSSOM views; other
/// rules are opaque entries so indices stay stable.
/// </summary>
public sealed class CssomRuleList
{
    private readonly List<Entry> _entries = [];
    private readonly Action _changed;

    internal CssomRuleList(Action changed)
    {
        _changed = changed;
        StyleRules = new StyleRuleView(_entries);
    }

    public int Count => _entries.Count;

    /// <summary>A live view of the style rules, with null entries for every other rule.</summary>
    public IReadOnlyList<CssomStyleRule?> StyleRules { get; }

    /// <summary>The grouping rule at <paramref name="index"/>, or null when the
    /// rule there is not a grouping rule.</summary>
    public CssomGroupingRule? GroupingRuleAt(int index) => (_entries[index] as Entry.Grouping)?.Rule;

    /// <summary>The CSSRule <c>type</c> of the rule at <paramref name="index"/>.</summary>
    public ushort TypeAt(int index) => _entries[index] switch
    {
        Entry.Style => 1,
        Entry.Grouping grouping => grouping.Rule.Type,
        Entry.Opaque { Source: AtRule at } => at.Name.ToLowerInvariant() switch
        {
            "charset" => 2,
            "import" => 3,
            "page" => 6,
            "keyframes" or "-webkit-keyframes" => 7,
            "namespace" => 10,
            "counter-style" => 11,
            "font-feature-values" => 14,
            _ => 5, // Opaque unknown rules use the font-face placeholder.
        },
        _ => 0,
    };

    /// <summary>The rules as the cascade reads them, with every CSSOM edit applied.</summary>
    internal IEnumerable<CssRule> CascadeRules => _entries.Select(entry => entry switch
    {
        Entry.Style style => style.Rule.CascadeRule,
        Entry.Grouping grouping => grouping.Rule.CascadeRule,
        Entry.Opaque opaque => opaque.Source,
        _ => throw new UnreachableException(),
    });

    internal void Insert(int index, CssRule rule)
    {
        Entry entry = rule switch
        {
            StyleRule style => new Entry.Style(new CssomStyleRule(style) { Changed = _changed }),
            AtRule at when CssomGroupingRule.IsGroupingRule(at) => new Entry.Grouping(new CssomGroupingRule(at) { Changed = _changed }),
            _ => new Entry.Opaque(rule),
        };
        _entries.Insert(index, entry);
    }

    internal void RemoveAt(int index) => _entries.RemoveAt(index);

    internal void Clear() => _entries.Clear();

    internal string CssTextAt(int index) => _entries[index] switch
    {
        Entry.Style style => style.Rule.CssText,
        Entry.Grouping grouping => grouping.Rule.CssText,
        _ => string.Empty,
    };

    /// <summary>CSSOM §6.3 parse a CSS rule: exactly one rule, and a style
    /// rule needs a block and a valid selector list. Throws SyntaxError.</summary>
    internal static CssRule ParseRule(string rule)
    {
        var parsed = CssParser.ParseStyleSheet(rule ?? string.Empty).Rules;
        if (parsed is not [var single]
            || (single is StyleRule style && (!HasBlock(rule!) || CssomStyleRule.TryParseSelectors(style.Prelude) is null)))
        {
            throw DomException.Create("SyntaxError", $"'{rule}' is not a valid rule.");
        }

        return single;
    }

    // CSS Syntax §5.4.3: a qualified rule that ends before its block is a parse
    // error, but the parser keeps it.
    private static bool HasBlock(string rule) =>
        Tokenizer.CssTokenizer.Tokenize(rule).Any(t => t.Type == Tokenizer.CssTokenType.LeftBrace);

    // The private constructor closes the set of entry cases.
    private abstract record Entry
    {
        private Entry()
        {
        }

        public sealed record Style(CssomStyleRule Rule) : Entry;

        public sealed record Grouping(CssomGroupingRule Rule) : Entry;

        public sealed record Opaque(CssRule Source) : Entry;
    }

    private sealed class StyleRuleView(List<Entry> entries) : IReadOnlyList<CssomStyleRule?>
    {
        public int Count => entries.Count;

        public CssomStyleRule? this[int index] => (entries[index] as Entry.Style)?.Rule;

        public IEnumerator<CssomStyleRule?> GetEnumerator()
        {
            foreach (var entry in entries)
            {
                yield return (entry as Entry.Style)?.Rule;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>
/// A live CSSOM grouping rule (CSSOM §6.4.4 CSSGroupingRule) for
/// <c>@media</c> and <c>@supports</c> (CSS Conditional 3 CSSConditionRule).
/// Child edits reach the cascade through the owning sheet.
/// </summary>
public sealed class CssomGroupingRule
{
    private readonly AtRule _source;
    private AtRule? _cascade;

    internal CssomGroupingRule(AtRule source)
    {
        _source = source;
        CssRules = new CssomRuleList(OnChildrenChanged);
        foreach (var child in source.Rules)
        {
            CssRules.Insert(CssRules.Count, child);
        }
    }

    /// <summary>Runs after an edit changes the rule. The owner sets it.</summary>
    internal Action? Changed { get; set; }

    internal static bool IsGroupingRule(AtRule rule) =>
        rule.Name.Equals("media", StringComparison.OrdinalIgnoreCase)
        || rule.Name.Equals("supports", StringComparison.OrdinalIgnoreCase);

    /// <summary>The rule in cascade form, with every CSSOM edit applied.</summary>
    internal AtRule CascadeRule => _cascade ??= _source with { Rules = [.. CssRules.CascadeRules] };

    public CssomRuleList CssRules { get; }

    public ushort Type => _source.Name.Equals("media", StringComparison.OrdinalIgnoreCase) ? (ushort)4 : (ushort)12;

    /// <summary>CSS Conditional 3 §7.1 <c>conditionText</c>: the prelude
    /// with its white space collapsed.</summary>
    public string ConditionText => PreludeText(_source.Prelude);

    public string CssText
    {
        get
        {
            var sb = new StringBuilder("@").Append(_source.Name.ToLowerInvariant()).Append(' ').Append(ConditionText).Append(" {");
            for (var i = 0; i < CssRules.Count; i++)
            {
                if (CssRules.CssTextAt(i) is { Length: > 0 } text)
                {
                    sb.Append(' ').Append(text);
                }
            }

            return sb.Append(" }").ToString();
        }
    }

    /// <summary>CSSOM §6.4.4 <c>insertRule</c>: throws SyntaxError for an
    /// invalid rule, HierarchyRequestError for <c>@import</c> and
    /// <c>@namespace</c>, and IndexSizeError past the end. Returns the index.</summary>
    public int InsertRule(string rule, int index)
    {
        var parsed = CssomRuleList.ParseRule(rule);
        if ((uint)index > (uint)CssRules.Count)
        {
            throw DomException.Create("IndexSizeError", $"The index {(uint)index} is past the end of the rule list.");
        }

        if (parsed is AtRule at
            && (at.Name.Equals("import", StringComparison.OrdinalIgnoreCase) || at.Name.Equals("namespace", StringComparison.OrdinalIgnoreCase)))
        {
            throw DomException.Create("HierarchyRequestError", $"'@{at.Name}' cannot be inside a grouping rule.");
        }

        CssRules.Insert(index, parsed);
        OnChildrenChanged();
        return index;
    }

    /// <summary>CSSOM §6.4.4 <c>deleteRule</c>: throws IndexSizeError when no
    /// rule has <paramref name="index"/>.</summary>
    public void DeleteRule(int index)
    {
        if ((uint)index >= (uint)CssRules.Count)
        {
            throw DomException.Create("IndexSizeError", $"No rule has the index {(uint)index}.");
        }

        CssRules.RemoveAt(index);
        OnChildrenChanged();
    }

    private void OnChildrenChanged()
    {
        _cascade = null;
        Changed?.Invoke();
    }

    private static string PreludeText(IReadOnlyList<CssComponentValue> prelude)
    {
        var sb = new StringBuilder();
        AppendText(sb, prelude);
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static void AppendText(StringBuilder sb, IReadOnlyList<CssComponentValue> values)
    {
        foreach (var value in values)
        {
            switch (value)
            {
                case CssTokenValue { Token: var token }:
                    sb.Append(token.Type switch
                    {
                        Tokenizer.CssTokenType.Whitespace => " ",
                        Tokenizer.CssTokenType.Colon => ":",
                        Tokenizer.CssTokenType.Comma => ",",
                        Tokenizer.CssTokenType.Delim => token.Delimiter.ToString(),
                        Tokenizer.CssTokenType.Number => CssValueSerializer.SerializeNumber(token.Number),
                        Tokenizer.CssTokenType.Percentage => CssValueSerializer.SerializeNumber(token.Number) + "%",
                        Tokenizer.CssTokenType.Dimension => CssValueSerializer.SerializeNumber(token.Number) + token.Unit,
                        _ => token.Value,
                    });
                    break;
                case CssFunction function:
                    sb.Append(function.Name).Append('(');
                    AppendText(sb, function.Values);
                    sb.Append(')');
                    break;
                case CssSimpleBlock block:
                    var (open, close) = block.StartToken switch
                    {
                        Tokenizer.CssTokenType.LeftSquare => ('[', ']'),
                        Tokenizer.CssTokenType.LeftBrace => ('{', '}'),
                        _ => ('(', ')'),
                    };
                    sb.Append(open);
                    AppendText(sb, block.Values);
                    sb.Append(close);
                    break;
            }
        }
    }
}
