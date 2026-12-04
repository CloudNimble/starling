using System.Text;
using Starling.Css.Parser;
using Starling.Css.Selectors;
using Starling.Dom;

namespace Starling.Css.Cssom;

/// <summary>
/// A live, mutable CSSOM declaration block (CSSOM §6.4 CSSStyleDeclaration),
/// backing both a style rule's <c>.style</c> and (via the binding layer) inline
/// styles. Declarations are an ordered list; later duplicates win on read but the
/// CSSOM keeps a single entry per property name.
/// </summary>
public sealed class CssomDeclarationBlock : CssStyleProperties
{
    private List<Entry>? _entries;

    // The parsed declarations, kept until the first edit. They feed the cascade
    // unchanged, so fallbacks such as `display:-webkit-box; display:flex` survive.
    private IReadOnlyList<CssDeclaration>? _original;

    // Tokens keeps the parsed value for the cascade, because the serialized
    // Value does not round-trip every token (strings lose their quotes).
    private sealed record Entry(string Name, string Value, bool Important, IReadOnlyList<CssComponentValue> Tokens);

    public CssomDeclarationBlock() { }

    public CssomDeclarationBlock(IEnumerable<CssDeclaration> declarations)
    {
        _original = [.. declarations];
    }

    private List<Entry> Entries
    {
        get
        {
            if (_entries is null)
            {
                _entries = [];
                foreach (var d in _original ?? [])
                {
                    SetRaw(d.Name.ToLowerInvariant(), SerializeComponentValues(d.Value), d.Important, d.Value);
                }
            }

            return _entries;
        }
    }

    private void OnEdited()
    {
        _original = null;
        Changed?.Invoke();
    }

    /// <summary>Runs after an edit changes the block. The owning rule sets it
    /// to update its sheet's cascade rules.</summary>
    internal Action? Changed { get; set; }

    /// <summary>The rule that owns the block. The rule sets it when it adopts the block.</summary>
    public override CssomStyleRule? ParentRule => Owner;

    internal CssomStyleRule? Owner { get; set; }

    /// <summary>The declarations in cascade form, one per property.</summary>
    internal IReadOnlyList<CssDeclaration> Declarations => _original ??
        [.. Entries.Select(e => new CssDeclaration(e.Name, e.Tokens, e.Important))];

    public override int Count => Entries.Count;

    public override string ItemName(int index) =>
        index >= 0 && index < Entries.Count ? Entries[index].Name : string.Empty;

    public override string GetPropertyValue(string name)
    {
        name = name.Trim();
        var key = name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant();
        foreach (var e in Entries)
        {
            if (e.Name == key)
            {
                return e.Value;
            }
        }

        return string.Empty;
    }

    public override string GetPropertyPriority(string name)
    {
        name = name.Trim();
        var key = name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant();
        foreach (var e in Entries)
        {
            if (e.Name == key)
            {
                return e.Important ? "important" : string.Empty;
            }
        }

        return string.Empty;
    }

    /// <summary>CSSOM §6.4.2 setProperty: parse + canonicalize the value, and
    /// only store it when it is well-formed; otherwise leave the block unchanged.</summary>
    public override void SetProperty(string name, string value, string? priority)
    {
        name = name.Trim();
        var key = name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant();
        var important = string.Equals(priority?.Trim(), "important", StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrEmpty(value))
        {
            RemoveProperty(key);
            return;
        }

        // Custom properties take the value verbatim (trimmed); known properties
        // are canonicalized and validated.
        string stored;
        if (key.StartsWith("--", StringComparison.Ordinal))
        {
            stored = value.Trim();
        }
        else if (key.Equals("unicode-range", StringComparison.OrdinalIgnoreCase))
        {
            // CSS Syntax §4.3.10 <urange> — special canonicalization.
            var canonical = UrangeParser.Canonicalize(value);
            if (canonical is null)
            {
                return; // invalid urange — leave property unchanged
            }

            stored = canonical;
        }
        else
        {
            var canonical = CssValueSerializer.Canonicalize(value);
            if (canonical is null)
            {
                return; // invalid value — do nothing (spec step)
            }

            stored = canonical;
        }

        var parsed = new CssParser($"{key}: {value}").ParseDeclarationList();
        SetRaw(key, stored, important, parsed.Count > 0 ? parsed[0].Value : []);
        OnEdited();
    }

    private void SetRaw(string key, string value, bool important, IReadOnlyList<CssComponentValue> tokens)
    {
        var entries = Entries;
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Name == key)
            {
                entries[i] = new Entry(key, value, important, tokens);
                return;
            }
        }
        entries.Add(new Entry(key, value, important, tokens));
    }

    public override string RemoveProperty(string name)
    {
        name = name.Trim();
        var key = name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant();
        for (var i = 0; i < Entries.Count; i++)
        {
            if (Entries[i].Name == key)
            {
                var old = Entries[i].Value;
                Entries.RemoveAt(i);
                OnEdited();
                return old;
            }
        }
        return string.Empty;
    }

    /// <summary>CSSOM §6.4.1 cssText getter — "serialize a CSS declaration block".</summary>
    public override string CssText
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var e in Entries)
            {
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }

                sb.Append(e.Name).Append(": ").Append(e.Value);
                if (e.Important)
                {
                    sb.Append(" !important");
                }

                sb.Append(';');
            }
            return sb.ToString();
        }
        set
        {
            Entries.Clear();
            var decls = new CssParser(value ?? string.Empty).ParseDeclarationList();
            foreach (var d in decls)
            {
                SetRaw(d.Name.ToLowerInvariant(), SerializeComponentValues(d.Value), d.Important, d.Value);
            }

            OnEdited();
        }
    }

    private static string SerializeComponentValues(IReadOnlyList<CssComponentValue> values)
    {
        // Reuse the canonical value serializer by reconstructing raw text and
        // re-tokenizing; falls back to the raw concatenation if canonicalization
        // rejects the value (e.g. stylesheet declarations we still want to expose).
        var raw = ComponentValuesToText(values);
        return CssValueSerializer.Canonicalize(raw) ?? raw.Trim();
    }

    private static string ComponentValuesToText(IReadOnlyList<CssComponentValue> values)
    {
        // Top-level declaration values lose interior whitespace during parsing
        // (the parser collapses whitespace for non-custom properties). Re-insert a
        // single space between adjacent top-level component values so multi-token
        // values such as `1px solid black` round-trip; Canonicalize then normalizes
        // comma spacing. Whitespace inside functions/blocks is preserved verbatim.
        var sb = new StringBuilder();
        for (var i = 0; i < values.Count; i++)
        {
            var v = values[i];
            if (v is CssTokenValue { Token.Type: Tokenizer.CssTokenType.Whitespace })
            {
                sb.Append(' ');
                continue;
            }
            if (sb.Length > 0 && sb[^1] != ' ')
            {
                sb.Append(' ');
            }

            sb.Append(ComponentValueText(v));
        }
        return sb.ToString();
    }

    private static string ComponentValueText(CssComponentValue value) => value switch
    {
        CssTokenValue token => TokenText(token.Token),
        CssFunction function => $"{function.Name}({ComponentValuesToText(function.Values)})",
        CssSimpleBlock block => $"{BlockStart(block.StartToken)}{ComponentValuesToText(block.Values)}{BlockEnd(block.StartToken)}",
        _ => string.Empty,
    };

    private static string TokenText(Tokenizer.CssToken token) => token.Type switch
    {
        Tokenizer.CssTokenType.Ident or Tokenizer.CssTokenType.String => token.Value,
        Tokenizer.CssTokenType.Hash => "#" + token.Value,
        Tokenizer.CssTokenType.Number => CssValueSerializer.SerializeNumber(token.Number),
        Tokenizer.CssTokenType.Percentage => CssValueSerializer.SerializeNumber(token.Number) + "%",
        Tokenizer.CssTokenType.Dimension => CssValueSerializer.SerializeNumber(token.Number) + token.Unit,
        Tokenizer.CssTokenType.Delim => token.Delimiter.ToString(),
        Tokenizer.CssTokenType.Whitespace => " ",
        Tokenizer.CssTokenType.Colon => ":",
        Tokenizer.CssTokenType.Comma => ",",
        Tokenizer.CssTokenType.Url => "url(" + token.Value + ")",
        _ => token.Value,
    };

    private static string BlockStart(Tokenizer.CssTokenType type) => type switch
    {
        Tokenizer.CssTokenType.LeftParen => "(",
        Tokenizer.CssTokenType.LeftSquare => "[",
        Tokenizer.CssTokenType.LeftBrace => "{",
        _ => string.Empty,
    };

    private static string BlockEnd(Tokenizer.CssTokenType type) => type switch
    {
        Tokenizer.CssTokenType.LeftParen => ")",
        Tokenizer.CssTokenType.LeftSquare => "]",
        Tokenizer.CssTokenType.LeftBrace => "}",
        _ => string.Empty,
    };
}

/// <summary>The members of CSSOM §6.1.1 StyleSheet that a CSS style sheet shares.</summary>
public interface IStyleSheet
{
    string Type { get; }
    string? Href { get; }
    string? Title { get; }
    bool Disabled { get; set; }
}

/// <summary>A live CSSOM style rule (CSSOM §6.4 CSSStyleRule) with a mutable
/// selector text and declaration block.</summary>
public sealed class CssomStyleRule
{
    private StyleRule _source;
    private string? _selectorText;

    /// <summary>A rule that belongs to no sheet.</summary>
    public CssomStyleRule(string selectorText, CssomDeclarationBlock style)
    {
        ArgumentNullException.ThrowIfNull(style);
        var prelude = CssParser.ParseStyleSheet($"{selectorText} {{ }}").Rules.OfType<StyleRule>().FirstOrDefault()?.Prelude ?? [];
        _source = new StyleRule(prelude, style.Declarations);
        Style = style;
        Style.Changed = OnStyleChanged;
        Style.Owner = this;
    }

    internal CssomStyleRule(StyleRule source)
    {
        _source = source;
        Style = new CssomDeclarationBlock(source.Declarations) { Changed = OnStyleChanged, Owner = this };
    }

    /// <summary>Runs after an edit changes the rule. The owning sheet sets it.</summary>
    internal Action? Changed { get; set; }

    /// <summary>The rule in cascade form, with every CSSOM edit applied.</summary>
    internal StyleRule CascadeRule => _source;

    /// <summary>The canonical serialization of the current selector.</summary>
    public string SelectorTextRaw => _selectorText ??= SerializeSelectors(_source.Prelude);

    public string SelectorText
    {
        get => SelectorTextRaw;
        set => TrySetSelectorText(value);
    }

    public string CssText => Style.CssText is { Length: > 0 } declarations
        ? $"{SelectorTextRaw} {{ {declarations} }}" : $"{SelectorTextRaw} {{ }}";

    public ushort Type => 1;

    public CssomDeclarationBlock Style { get; }

    /// <summary>CSSOM §6.4.3 selectorText setter: parse the new selector; on a
    /// parse error, leave it unchanged (return false). On success, store the
    /// canonical serialization.</summary>
    public bool TrySetSelectorText(string value)
    {
        if (CssParser.ParseStyleSheet($"{value} {{ }}").Rules.OfType<StyleRule>().FirstOrDefault() is not { } rule
            || TryParseSelectors(rule.Prelude) is not { } parsed)
        {
            return false;
        }

        _selectorText = SelectorSerializer.Serialize(parsed);
        _source = _source with { Prelude = rule.Prelude };
        Changed?.Invoke();
        return true;
    }

    private void OnStyleChanged()
    {
        _source = _source with { Declarations = Style.Declarations };
        Changed?.Invoke();
    }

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

    private static string SerializeSelectors(IReadOnlyList<CssComponentValue> prelude)
    {
        try
        {
            var list = SelectorParser.ParseSelectorList(prelude);
            return list.Selectors.Count == 0 ? string.Empty : SelectorSerializer.Serialize(list);
        }
        catch
        {
            return string.Empty;
        }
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

/// <summary>A live CSSOM style sheet (CSSOM §6.1.2 CSSStyleSheet): the sheet of
/// a <c>&lt;style&gt;</c> element or a constructed sheet. The cascade reads
/// <see cref="CascadeSheet"/>, so a CSSOM edit changes computed style. Only
/// style rules are exposed as CSSStyleRule objects; other rules are opaque
/// entries so indices stay stable.</summary>
public sealed class CssomStyleSheet : IStyleSheet
{
    // _rules[i] is the CSSOM view of _sources[i] when that rule is a style rule.
    private readonly List<CssRule> _sources = [];
    private readonly List<CssomStyleRule?> _rules = [];
    private readonly HashSet<Node> _adopters = [];
    private string _text;
    private bool _disabled;
    private StyleSheet? _cascade;

    public CssomStyleSheet(StyleSheet parsed)
        : this(parsed, ownerNode: null)
    {
    }

    internal CssomStyleSheet(StyleSheet parsed, Element? ownerNode, string? href = null)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        _text = parsed.Source;
        OwnerNode = ownerNode;
        Href = href;
        foreach (var rule in parsed.Rules)
        {
            Insert(_rules.Count, rule);
        }

        _cascade = parsed;
    }

    private CssomStyleSheet(Document constructorDocument, bool disabled)
    {
        _text = string.Empty;
        ConstructorDocument = constructorDocument;
        _disabled = disabled;
    }

    /// <summary>CSSOM §6.1.2 <c>new CSSStyleSheet()</c>: an empty constructed
    /// sheet that only roots whose node document is
    /// <paramref name="constructorDocument"/> can adopt.</summary>
    public static CssomStyleSheet Construct(Document constructorDocument, bool disabled)
    {
        ArgumentNullException.ThrowIfNull(constructorDocument);
        return new(constructorDocument, disabled);
    }

    /// <summary>The <c>&lt;style&gt;</c> or <c>&lt;link&gt;</c> element of the
    /// sheet, or null for a constructed sheet.</summary>
    public Element? OwnerNode { get; }

    /// <summary>The document a constructed sheet was made for, or null when
    /// the sheet was not constructed.</summary>
    public Document? ConstructorDocument { get; }

    public string Type => "text/css";
    /// <summary>The absolute URL a <c>&lt;link&gt;</c> sheet was fetched from;
    /// null for other sheets.</summary>
    public string? Href { get; }
    public string? Title => null;

    /// <summary>A disabled sheet contributes no rules to the cascade.</summary>
    public bool Disabled
    {
        get => _disabled;
        set
        {
            if (_disabled != value)
            {
                _disabled = value;
                MarkChanged();
            }
        }
    }

    /// <summary>The style rules, including null placeholders for non-style rules.</summary>
    public IReadOnlyList<CssomStyleRule?> Rules => _rules;

    /// <summary>The rules as the cascade reads them. Each CSSOM edit replaces
    /// this object.</summary>
    public StyleSheet CascadeSheet => _cascade ??= new StyleSheet(
        _text,
        _disabled ? [] : [.. _sources.Select((source, i) => _rules[i]?.CascadeRule ?? source)],
        StyleOrigin.Author);

    /// <summary>The lowercased at-rule keyword at <paramref name="index"/> when the
    /// rule there is a non-style at-rule (e.g. "media", "page", "font-face",
    /// "namespace", "import", "keyframes", "supports"); otherwise null.</summary>
    public string? AtRuleNameAt(int index) =>
        index >= 0 && index < _sources.Count && _sources[index] is AtRule at ? at.Name.ToLowerInvariant() : null;

    public int AtRuleTypeAt(int index) => AtRuleNameAt(index) switch
    {
        "charset" => 2,
        "import" => 3,
        "media" => 4,
        "page" => 6,
        "keyframes" or "-webkit-keyframes" => 7,
        "namespace" => 10,
        "counter-style" => 11,
        "supports" => 12,
        "font-feature-values" => 14,
        _ => 5, // Opaque unknown rules use the font-face placeholder.
    };

    /// <summary>CSSOM §6.1.2 <c>insertRule</c>. Throws IndexSizeError when
    /// <paramref name="index"/> is past the end and SyntaxError when
    /// <paramref name="rule"/> is not exactly one valid rule. Returns the index.</summary>
    public int InsertRule(string rule, int index)
    {
        if ((uint)index > (uint)_rules.Count)
        {
            throw DomException.Create("IndexSizeError", $"The index {(uint)index} is past the end of the rule list.");
        }

        var parsed = CssParser.ParseStyleSheet(rule ?? string.Empty).Rules;
        if (parsed is not [var single]
            || (single is StyleRule style && (!HasBlock(rule!) || CssomStyleRule.TryParseSelectors(style.Prelude) is null))
            || (single is AtRule at && IsImport(at) && ConstructorDocument is not null))
        {
            throw DomException.Create("SyntaxError", $"'{rule}' is not a valid rule for this sheet.");
        }

        Insert(index, single);
        MarkChanged();
        return index;
    }

    /// <summary>CSSOM §6.1.2 <c>deleteRule</c>. Throws IndexSizeError when no
    /// rule has <paramref name="index"/>.</summary>
    public void DeleteRule(int index)
    {
        if ((uint)index >= (uint)_rules.Count)
        {
            throw DomException.Create("IndexSizeError", $"No rule has the index {(uint)index}.");
        }

        _sources.RemoveAt(index);
        _rules.RemoveAt(index);
        MarkChanged();
    }

    /// <summary>The legacy <c>removeRule</c>: <see cref="DeleteRule"/>.</summary>
    public void RemoveRule(int index) => DeleteRule(index);

    /// <summary>CSSOM §6.1.2 <c>replaceSync</c>: replaces every rule with the
    /// rules of <paramref name="text"/>, without <c>@import</c> rules. Throws
    /// NotAllowedError on a sheet that was not constructed.</summary>
    public void ReplaceSync(string text)
    {
        if (ConstructorDocument is null)
        {
            throw DomException.Create("NotAllowedError", "Only a constructed style sheet can be replaced.");
        }

        var parsed = CssParser.ParseStyleSheet(text ?? string.Empty);
        _sources.Clear();
        _rules.Clear();
        foreach (var rule in parsed.Rules)
        {
            if (rule is not AtRule at || !IsImport(at))
            {
                Insert(_rules.Count, rule);
            }
        }

        _text = parsed.Source;
        MarkChanged();
    }

    internal void AddAdopter(Node root) => _adopters.Add(root);

    internal void RemoveAdopter(Node root) => _adopters.Remove(root);

    private void Insert(int index, CssRule rule)
    {
        _sources.Insert(index, rule);
        _rules.Insert(index, rule is StyleRule style ? new CssomStyleRule(style) { Changed = MarkChanged } : null);
    }

    private void MarkChanged()
    {
        _cascade = null;
        OwnerNode?.OwnerDocument?.NotifyStyleSheetsChanged();
        foreach (var root in _adopters)
        {
            root.OwnerDocument?.NotifyStyleSheetsChanged();
        }
    }

    // CSS Syntax §5.4.3: a qualified rule that ends before its block is a parse
    // error, but the parser keeps it.
    private static bool HasBlock(string rule) =>
        Tokenizer.CssTokenizer.Tokenize(rule).Any(t => t.Type == Tokenizer.CssTokenType.LeftBrace);

    private static bool IsImport(AtRule rule) => rule.Name.Equals("import", StringComparison.OrdinalIgnoreCase);
}
