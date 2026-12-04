using Starling.Css.Tokenizer;

namespace Starling.Css.Parser;

public sealed record StyleSheet(
    string Source,
    IReadOnlyList<CssRule> Rules,
    StyleOrigin Origin = StyleOrigin.Author)
{
    /// <summary>The media query list the sheet's style rules apply under,
    /// such as the <c>media</c> attribute of its <c>&lt;style&gt;</c> or
    /// <c>&lt;link&gt;</c> element (HTML §4.2.4, §4.2.6); null for all media.
    /// The cascade evaluates it against the current media context.</summary>
    public string? Media { get; init; }
}

public abstract record CssRule;

public sealed record StyleRule(
    IReadOnlyList<CssComponentValue> Prelude,
    IReadOnlyList<CssDeclaration> Declarations,
    IReadOnlyList<CssRule>? NestedRules = null) : CssRule
{
    public IReadOnlyList<CssRule> NestedRulesOrEmpty => NestedRules ?? [];
}

public sealed record AtRule(
    string Name,
    IReadOnlyList<CssComponentValue> Prelude,
    IReadOnlyList<CssRule> Rules,
    IReadOnlyList<CssDeclaration> Declarations) : CssRule;

public sealed record CssDeclaration(
    string Name,
    IReadOnlyList<CssComponentValue> Value,
    bool Important = false);

public abstract record CssComponentValue;

public sealed record CssTokenValue(CssToken Token) : CssComponentValue;

public sealed record CssSimpleBlock(
    CssTokenType StartToken,
    IReadOnlyList<CssComponentValue> Values) : CssComponentValue;

public sealed record CssFunction(
    string Name,
    IReadOnlyList<CssComponentValue> Values) : CssComponentValue;
