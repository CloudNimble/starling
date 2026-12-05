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

    /// <summary>CSS Nesting 1 §3.2: declarations of a style rule's block that
    /// follow a nested rule, or that sit directly in a nested group rule. The
    /// prelude is <c>&amp;</c>, so they match like their parent rule.</summary>
    public required bool IsNestedDeclarations { get; init; }
}

public sealed record AtRule(
    string Name,
    IReadOnlyList<CssComponentValue> Prelude,
    IReadOnlyList<CssRule> Rules,
    IReadOnlyList<CssDeclaration> Declarations) : CssRule
{
    /// <summary>True when the rule ended with a <c>{}</c> block rather than a
    /// semicolon, so <c>@layer a {}</c> differs from <c>@layer a;</c>.</summary>
    public required bool HasBlock { get; init; }

    /// <summary>True for a block that holds an imported sheet's rules under
    /// the import's conditions, so name-defining rules inside it count as
    /// top level.</summary>
    internal bool FromImport { get; init; }
}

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
