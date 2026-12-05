// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Css.Parser;
using Starling.Css.Selectors;
using Starling.Css.Tokenizer;

namespace Starling.Css.Cssom;

/// <summary>A live CSSOM style rule (CSSOM §6.4.3 CSSStyleRule) with a
/// mutable selector, declaration block and nested rules (CSS Nesting 1 §5.1).</summary>
public sealed class CssomStyleRule : CssomGroupingRule
{
    private readonly bool _nested;
    private IReadOnlyList<CssComponentValue> _prelude;
    private string? _selectorText;

    /// <summary>A top-level rule that belongs to no sheet.</summary>
    public CssomStyleRule(string selectorText, CssomDeclarationBlock style)
        : base([], CssomRuleContext.StyleRule)
    {
        ArgumentNullException.ThrowIfNull(style);
        _prelude = CssParser.ParseStyleSheet($"{selectorText} {{ }}").Rules.OfType<StyleRule>().FirstOrDefault()?.Prelude ?? [];
        Style = style;
        Style.Owner = this;
        Style.Changed = Invalidate;
    }

    internal CssomStyleRule(StyleRule source, bool nested)
        : base(source.NestedRulesOrEmpty, CssomRuleContext.StyleRule)
    {
        _nested = nested;
        _prelude = source.Prelude;
        Style = new CssomDeclarationBlock(source.Declarations) { Owner = this };
        Style.Changed = Invalidate;
    }

    public override ushort Type => 1;

    /// <summary>CSSOM §6.4.3: the serialized selector list. Setting text that
    /// does not parse as a selector list leaves the rule unchanged.</summary>
    public string SelectorText
    {
        get => _selectorText ??= SerializeSelectors(_prelude, _nested) ?? string.Empty;
        set => TrySetSelectorText(value);
    }

    public CssomDeclarationBlock Style { get; }

    /// <summary>CSS Typed OM 1 § 3: the rule's declarations as typed values.</summary>
    public TypedOm.StylePropertyMap StyleMap => TypedOm.StylePropertyMapReadOnly.ForRule(this);

    /// <summary>CSSOM §6.4.3 selectorText setter. Returns false and leaves the
    /// selector unchanged when <paramref name="value"/> does not parse.</summary>
    public bool TrySetSelectorText(string value)
    {
        if (CssParser.ParseStyleSheet($"{value} {{ }}").Rules is not [StyleRule rule]
            || SerializeSelectors(rule.Prelude, _nested) is not { } serialized)
        {
            return false;
        }

        _prelude = rule.Prelude;
        _selectorText = serialized;
        Invalidate();
        return true;
    }

    private protected override CssRule BuildCascadeRule()
    {
        var nested = ChildCascadeRules();
        return new StyleRule(_prelude, Style.Declarations, nested.Count == 0 ? null : nested) { IsNestedDeclarations = false };
    }

    // CSSOM §6.4.2 "serialize a CSS rule" for CSSStyleRule.
    internal override string Serialize()
    {
        var declarations = Style.CssText;
        var children = ChildTexts().ToList();
        if (children.Count == 0)
        {
            return declarations.Length == 0 ? $"{SelectorText} {{ }}" : $"{SelectorText} {{ {declarations} }}";
        }

        if (declarations.Length > 0)
        {
            children.Insert(0, declarations);
        }

        return CssomText.Block(SelectorText, children);
    }

    internal static bool SelectorsAreValid(IReadOnlyList<CssComponentValue> prelude, bool nested) =>
        SerializeSelectors(prelude, nested) is not null;

    /// <summary>The selector list of a style rule prelude, or null when the
    /// prelude is not a valid selector list.</summary>
    internal static SelectorList? TryParseSelectors(IReadOnlyList<CssComponentValue> prelude)
    {
        try
        {
            var list = SelectorParser.ParseSelectorList(prelude);
            return list.Selectors.Count > 0 && SelectorListIsValid(list) ? list : null;
        }
        catch
        {
            return null;
        }
    }

    // CSS Nesting 1 §2: a nested selector is relative and may hold `&`. Each
    // `&` stands in as :scope, and a leading combinator gets a :scope subject,
    // so the selector parser checks it; the serialization swaps them back.
    private static string? SerializeSelectors(IReadOnlyList<CssComponentValue> prelude, bool nested)
    {
        if (!nested)
        {
            return TryParseSelectors(prelude) is { } list ? SelectorSerializer.Serialize(list) : null;
        }

        var pieces = new List<string>();
        foreach (var piece in SplitTopLevelCommas(prelude))
        {
            var sb = new StringBuilder();
            var relative = piece.FirstOrDefault(v => v is not CssTokenValue { Token.Type: CssTokenType.Whitespace })
                is CssTokenValue { Token: { Type: CssTokenType.Delim, Delimiter: '>' or '+' or '~' } };
            if (relative)
            {
                sb.Append(":scope ");
            }

            foreach (var value in piece)
            {
                if (value is CssTokenValue { Token: { Type: CssTokenType.Delim, Delimiter: '&' } })
                {
                    sb.Append(":scope");
                }
                else if (value is CssTokenValue { Token: { Type: CssTokenType.Ident, Value: var ident } }
                    && ident.Equals("scope", StringComparison.OrdinalIgnoreCase))
                {
                    // An authored :scope would come back as `&`.
                    return null;
                }
                else
                {
                    CssomText.Append(sb, value);
                }
            }

            var rule = CssParser.ParseStyleSheet($"{sb} {{ }}").Rules;
            if (rule is not [StyleRule parsed] || TryParseSelectors(parsed.Prelude) is not { Selectors.Count: 1 } list)
            {
                return null;
            }

            var text = SelectorSerializer.Serialize(list);
            if (relative && text.StartsWith(":scope ", StringComparison.Ordinal))
            {
                text = text[":scope ".Length..];
            }

            pieces.Add(text.Replace(":scope", "&", StringComparison.Ordinal));
        }

        return pieces.Count == 0 ? null : string.Join(", ", pieces);
    }

    private static List<List<CssComponentValue>> SplitTopLevelCommas(IReadOnlyList<CssComponentValue> prelude)
    {
        var pieces = new List<List<CssComponentValue>> { new() };
        foreach (var value in prelude)
        {
            if (value is CssTokenValue { Token.Type: CssTokenType.Comma })
            {
                pieces.Add([]);
            }
            else
            {
                pieces[^1].Add(value);
            }
        }

        return pieces.All(p => p.Any(v => v is not CssTokenValue { Token.Type: CssTokenType.Whitespace })) ? pieces : [];
    }

    /// <summary>Validity gate for selector parsing: every complex selector must
    /// have produced at least one compound, and any nth-style pseudo argument must
    /// have parsed cleanly via the An+B grammar.</summary>
    private static bool SelectorListIsValid(SelectorList list)
    {
        foreach (var complex in list.Selectors)
        {
            if (complex.Parts.Count == 0)
            {
                return false;
            }

            foreach (var part in complex.Parts)
            {
                if (part.Compound.SimpleSelectors.Count == 0)
                {
                    return false;
                }

                foreach (var simple in part.Compound.SimpleSelectors)
                {
                    if (simple is PseudoClassSelector { Argument: NthArgument { IsValid: false } })
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }
}
