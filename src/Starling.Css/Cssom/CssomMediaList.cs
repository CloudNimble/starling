// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Css.Parser;
using Starling.Css.Tokenizer;
using Starling.Dom;

namespace Starling.Css.Cssom;

/// <summary>A live list of media queries (CSSOM §4.2 MediaList) of a style
/// sheet, an <c>@media</c> rule or an <c>@import</c> rule. Each query is held
/// in its serialized form.</summary>
public sealed class CssomMediaList
{
    private readonly List<string> _queries = [];
    private readonly Action? _changed;

    internal CssomMediaList(string text, Action? changed)
    {
        _changed = changed;
        _queries.AddRange(Parse(text));
    }

    internal CssomMediaList(IReadOnlyList<CssComponentValue> prelude, Action? changed)
    {
        _changed = changed;
        _queries.AddRange(Split(prelude).Select(SerializeQuery));
    }

    /// <summary>CSSOM §4.2 "serialize a media query list": the queries joined
    /// by a comma and a space. Setting it replaces every query.</summary>
    public string MediaText
    {
        get => string.Join(", ", _queries);
        set
        {
            _queries.Clear();
            _queries.AddRange(Parse(value ?? string.Empty));
            _changed?.Invoke();
        }
    }

    public int Length => _queries.Count;

    /// <summary>The query at <paramref name="index"/>, or null past the end.</summary>
    public string? Item(int index) => (uint)index < (uint)_queries.Count ? _queries[index] : null;

    /// <summary>CSSOM §4.2 <c>appendMedium</c>: adds one query unless it is
    /// already in the list or <paramref name="medium"/> is not one query.</summary>
    public void AppendMedium(string medium)
    {
        if (Parse(medium) is not [var query] || _queries.Contains(query, StringComparer.Ordinal))
        {
            return;
        }

        _queries.Add(query);
        _changed?.Invoke();
    }

    /// <summary>CSSOM §4.2 <c>deleteMedium</c>: removes each query equal to
    /// <paramref name="medium"/>. Throws NotFoundError when none is.</summary>
    public void DeleteMedium(string medium)
    {
        var removed = Parse(medium) is [var query] ? _queries.RemoveAll(q => q == query) : 0;
        if (removed == 0)
        {
            throw DomException.Create("NotFoundError", $"The media list has no medium '{medium}'.");
        }

        _changed?.Invoke();
    }

    /// <summary>The list as an <c>@media</c> prelude for the cascade.</summary>
    internal IReadOnlyList<CssComponentValue> Prelude =>
        CssParser.ParseStyleSheet($"@media {MediaText} {{}}").Rules is [AtRule rule] ? rule.Prelude : [];

    private static List<string> Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var prelude = CssParser.ParseStyleSheet($"@media {text} {{}}").Rules is [AtRule rule] ? rule.Prelude : [];
        return [.. Split(prelude).Select(SerializeQuery)];
    }

    private static IEnumerable<List<CssComponentValue>> Split(IReadOnlyList<CssComponentValue> prelude)
    {
        var current = new List<CssComponentValue>();
        foreach (var value in prelude)
        {
            if (value is CssTokenValue { Token.Type: CssTokenType.Comma })
            {
                yield return current;
                current = [];
                continue;
            }

            if (value is not CssTokenValue { Token.Type: CssTokenType.Whitespace })
            {
                current.Add(value);
            }
        }

        if (current.Count > 0 || prelude.Count > 0)
        {
            yield return current;
        }
    }

    // Media Queries 4 §3 and CSSOM §4.2 "serialize a media query": keywords
    // and feature names in lowercase, `all and` dropped before a condition,
    // and a query that does not parse becomes `not all`.
    private static string SerializeQuery(List<CssComponentValue> parts)
    {
        if (parts.Count == 0)
        {
            return "not all";
        }

        var words = new List<string>();
        var index = 0;
        string? modifier = null;
        if (Ident(parts, index) is "not" or "only" && Ident(parts, index + 1) is { } typeAfter && typeAfter != "and")
        {
            modifier = Ident(parts, index);
            index++;
        }

        string? type = null;
        if (Ident(parts, index) is { } ident && ident is not ("and" or "or" or "not" or "only"))
        {
            type = ident;
            index++;
        }
        else if (modifier is not null)
        {
            return "not all";
        }

        if (type is not null)
        {
            if (index < parts.Count && Ident(parts, index) != "and")
            {
                return "not all";
            }

            if (index < parts.Count)
            {
                index++;
                if (index >= parts.Count)
                {
                    return "not all";
                }
            }

            if (modifier is not null || type != "all" || index >= parts.Count)
            {
                if (modifier is not null)
                {
                    words.Add(modifier);
                }

                words.Add(type);
                if (index < parts.Count)
                {
                    words.Add("and");
                }
            }
        }

        if (index < parts.Count)
        {
            if (Condition(parts, index) is not { } condition)
            {
                return "not all";
            }

            words.Add(condition);
        }

        return string.Join(' ', words);
    }

    private static string? Condition(List<CssComponentValue> parts, int start)
    {
        var words = new List<string>();
        var expectOperand = true;
        for (var i = start; i < parts.Count; i++)
        {
            if (expectOperand)
            {
                if (Ident(parts, i) == "not")
                {
                    words.Add("not");
                    continue;
                }

                if (parts[i] is not CssSimpleBlock { StartToken: CssTokenType.LeftParen } block || InParens(block) is not { } text)
                {
                    return null;
                }

                words.Add(text);
                expectOperand = false;
            }
            else
            {
                if (Ident(parts, i) is not ("and" or "or") || i == parts.Count - 1)
                {
                    return null;
                }

                words.Add(Ident(parts, i)!);
                expectOperand = true;
            }
        }

        return expectOperand ? null : string.Join(' ', words);
    }

    // `(name: value)`, `(name)`, a range, or a nested condition.
    private static string? InParens(CssSimpleBlock block)
    {
        var values = block.Values.Where(v => v is not CssTokenValue { Token.Type: CssTokenType.Whitespace }).ToList();
        if (values.Count == 0)
        {
            return null;
        }

        if (values[0] is CssSimpleBlock || Ident(values, 0) == "not")
        {
            return Condition(values, 0) is { } nested ? $"({nested})" : null;
        }

        if (values is [CssTokenValue { Token.Type: CssTokenType.Ident } name])
        {
            return $"({name.Token.Value.ToLowerInvariant()})";
        }

        var colon = values.FindIndex(v => v is CssTokenValue { Token.Type: CssTokenType.Colon });
        if (colon == 1 && values[0] is CssTokenValue { Token.Type: CssTokenType.Ident } feature && values.Count > 2)
        {
            return $"({feature.Token.Value.ToLowerInvariant()}: {CssomText.Prelude(values[2..])})";
        }

        // A range such as `(400px <= width)`: operators stay joined.
        var sb = new StringBuilder("(");
        foreach (var value in values)
        {
            if (value is CssTokenValue { Token.Type: CssTokenType.Delim, Token.Delimiter: '=' } && sb[^1] is '<' or '>')
            {
                sb.Append('=');
                continue;
            }

            if (sb.Length > 1)
            {
                sb.Append(' ');
            }

            sb.Append(value is CssTokenValue { Token.Type: CssTokenType.Ident } word ? word.Token.Value.ToLowerInvariant() : CssomText.Verbatim([value]));
        }

        return sb.Append(')').ToString();
    }

    private static string? Ident(List<CssComponentValue> parts, int index) =>
        index < parts.Count && parts[index] is CssTokenValue { Token.Type: CssTokenType.Ident } ident
            ? ident.Token.Value.ToLowerInvariant()
            : null;
}
