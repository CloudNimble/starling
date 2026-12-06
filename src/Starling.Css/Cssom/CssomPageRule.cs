// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Css.Parser;
using Starling.Css.Selectors;
using Starling.Css.Tokenizer;

namespace Starling.Css.Cssom;

/// <summary>An <c>@page</c> rule (CSSOM §6.4.6 CSSPageRule). Starling does
/// not paginate, so the rule only round-trips through the CSSOM. Its margin
/// rules stay in the cascade form but have no CSSOM view.</summary>
public sealed class CssomPageRule : CssomGroupingRule
{
    private readonly AtRule _source;
    private string _selectorText;

    internal CssomPageRule(AtRule source, string selectorText)
        : base(source.Rules, CssomRuleContext.PageRule, SelectorParseContext.Default)
    {
        _source = source;
        _selectorText = selectorText;
        Style = new CssomPageDescriptors(source.Declarations, Invalidate, this);
    }

    public override ushort Type => 6;

    /// <summary>The page selector list. Setting text that is not one leaves it unchanged.</summary>
    public string SelectorText
    {
        get => _selectorText;
        set
        {
            // Parse the text itself: an at-rule prelude drops the white space
            // that makes `named :first` invalid.
            var tokens = new CssParser(value ?? string.Empty).ParseComponentValueList()
                .SkipWhile(IsWhitespace).Reverse().SkipWhile(IsWhitespace).Reverse().ToList();
            if (SelectorTextOf(tokens) is { } selectorText)
            {
                _selectorText = selectorText;
                Invalidate();
            }
        }
    }

    public CssomPageDescriptors Style { get; }

    private static string MarginText(AtRule margin) =>
        new CssomDeclarationBlock(margin.Declarations).CssText is { Length: > 0 } declarations
            ? $"@{margin.Name.ToLowerInvariant()} {{ {declarations} }}"
            : $"@{margin.Name.ToLowerInvariant()} {{ }}";

    private static bool IsWhitespace(CssComponentValue value) => value is CssTokenValue { Token.Type: CssTokenType.Whitespace };

    internal override string Serialize()
    {
        var head = _selectorText.Length == 0 ? "@page" : $"@page {_selectorText}";
        var body = string.Join(' ', new[] { Style.CssText }.Concat(_source.Rules.OfType<AtRule>().Select(MarginText)).Where(t => t.Length > 0));
        return body.Length > 0 ? $"{head} {{ {body} }}" : $"{head} {{ }}";
    }

    private protected override CssRule BuildCascadeRule() => _source with
    {
        Prelude = CssParser.ParseStyleSheet($"@page {_selectorText} {{}}").Rules is [AtRule rule] ? rule.Prelude : [],
        Declarations = Style.Declarations,
        Rules = ChildCascadeRules(),
    };

    // CSS Paged Media 3 §4: <page-selector># where a page selector is an
    // optional name and any of :left, :right, :first and :blank.
    internal static string? SelectorTextOf(IReadOnlyList<CssComponentValue> prelude)
    {
        var selectors = new List<string>();
        var current = new StringBuilder();
        var afterColon = false;
        var afterSpace = false;
        foreach (var value in prelude)
        {
            switch (value)
            {
                case CssTokenValue { Token.Type: CssTokenType.Whitespace }:
                    afterSpace = current.Length > 0;
                    break;
                case CssTokenValue { Token.Type: CssTokenType.Comma } when current.Length > 0 && !afterColon:
                    selectors.Add(current.ToString());
                    current.Clear();
                    afterSpace = false;
                    break;
                case CssTokenValue { Token.Type: CssTokenType.Colon } when !afterColon && !afterSpace:
                    afterColon = true;
                    break;
                case CssTokenValue { Token: { Type: CssTokenType.Ident, Value: var ident } } when afterColon:
                    var pseudo = ident.ToLowerInvariant();
                    if (pseudo is not ("left" or "right" or "first" or "blank"))
                    {
                        return null;
                    }

                    current.Append(':').Append(pseudo);
                    afterColon = false;
                    break;
                case CssTokenValue { Token: { Type: CssTokenType.Ident, Value: var name } } when current.Length == 0 && !afterSpace:
                    current.Append(SelectorSerializer.SerializeIdent(name));
                    break;
                default:
                    return null;
            }
        }

        if (afterColon || (current.Length == 0 && selectors.Count > 0))
        {
            return null;
        }

        if (current.Length > 0)
        {
            selectors.Add(current.ToString());
        }

        return string.Join(", ", selectors);
    }
}

/// <summary>The descriptors of an <c>@page</c> rule (CSSOM §6.4.6 CSSPageDescriptors).</summary>
public sealed class CssomPageDescriptors : CssStyleDeclaration
{
    private readonly CssomDeclarationBlock _block;
    private readonly CssomPageRule _rule;

    internal CssomPageDescriptors(IReadOnlyList<CssDeclaration> declarations, Action changed, CssomPageRule rule)
    {
        _rule = rule;
        _block = new CssomDeclarationBlock(declarations, DeclarationContext.Page) { Changed = changed };
    }

    internal IReadOnlyList<CssDeclaration> Declarations => _block.Declarations;

    public override CssomRule? ParentRule => _rule;

    public override string CssText
    {
        get => _block.CssText;
        set => _block.CssText = value;
    }

    public override int Count => _block.Count;

    public override string ItemName(int index) => _block.ItemName(index);

    public override string GetPropertyValue(string property) => _block.GetPropertyValue(property);

    public override string GetPropertyPriority(string property) => _block.GetPropertyPriority(property);

    public override void SetProperty(string property, string value, string? priority) => _block.SetProperty(property, value, priority);

    public override string RemoveProperty(string property) => _block.RemoveProperty(property);

    public string Margin
    {
        get => GetPropertyValue("margin");
        set => SetProperty("margin", value, string.Empty);
    }

    public string MarginTop
    {
        get => GetPropertyValue("margin-top");
        set => SetProperty("margin-top", value, string.Empty);
    }

    public string MarginRight
    {
        get => GetPropertyValue("margin-right");
        set => SetProperty("margin-right", value, string.Empty);
    }

    public string MarginBottom
    {
        get => GetPropertyValue("margin-bottom");
        set => SetProperty("margin-bottom", value, string.Empty);
    }

    public string MarginLeft
    {
        get => GetPropertyValue("margin-left");
        set => SetProperty("margin-left", value, string.Empty);
    }

    public string Size
    {
        get => GetPropertyValue("size");
        set => SetProperty("size", value, string.Empty);
    }

    public string PageOrientation
    {
        get => GetPropertyValue("page-orientation");
        set => SetProperty("page-orientation", value, string.Empty);
    }

    public string Marks
    {
        get => GetPropertyValue("marks");
        set => SetProperty("marks", value, string.Empty);
    }

    public string Bleed
    {
        get => GetPropertyValue("bleed");
        set => SetProperty("bleed", value, string.Empty);
    }
}
