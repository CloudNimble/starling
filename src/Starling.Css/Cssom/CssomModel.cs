using System.Text;
using Starling.Css.Parser;
using Starling.Css.Properties;

namespace Starling.Css.Cssom;

/// <summary>What a declaration block holds, which decides the declarations
/// that are valid in it.</summary>
internal enum DeclarationContext
{
    Unknown = 0,

    /// <summary>Properties, as in a style rule or keyframe.</summary>
    Style,

    /// <summary>The descriptors of <c>@font-face</c>.</summary>
    FontFace,

    /// <summary>The descriptors of <c>@page</c> and properties.</summary>
    Page,
}

/// <summary>
/// A live, mutable CSSOM declaration block (CSSOM §6.4 CSSStyleDeclaration),
/// backing both a style rule's <c>.style</c> and (via the binding layer) inline
/// styles. Declarations are an ordered list; later duplicates win on read but the
/// CSSOM keeps a single entry per property name.
/// </summary>
public sealed class CssomDeclarationBlock : CssStyleProperties
{
    private readonly DeclarationContext _context;
    private List<Entry>? _entries;

    // The valid parsed declarations, kept until the first edit. They feed the
    // cascade unchanged, so fallbacks such as `display:-webkit-box;
    // display:flex` survive.
    private IReadOnlyList<CssDeclaration>? _original;

    // Tokens keeps the parsed value for the cascade, because the serialized
    // Value does not round-trip every token (strings lose their quotes).
    private sealed record Entry(string Name, string Value, bool Important, IReadOnlyList<CssComponentValue> Tokens);

    /// <summary>An empty block of properties.</summary>
    public CssomDeclarationBlock()
    {
        _context = DeclarationContext.Style;
    }

    /// <summary>A block of properties. A declaration whose name is not a
    /// property or whose value does not match the property's grammar is
    /// dropped.</summary>
    public CssomDeclarationBlock(IEnumerable<CssDeclaration> declarations)
        : this(declarations, DeclarationContext.Style)
    {
    }

    internal CssomDeclarationBlock(IEnumerable<CssDeclaration> declarations, DeclarationContext context)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        if (context == DeclarationContext.Unknown)
        {
            throw new ArgumentOutOfRangeException(nameof(context));
        }

        _context = context;
        _original = [.. declarations.Where(IsValid)];
    }

    // CSS Syntax 3 §8.2, CSSOM §6.6: a declaration that is not valid in the
    // block's context is dropped.
    private bool IsValid(CssDeclaration declaration)
    {
        var name = declaration.Name.ToLowerInvariant();
        return _context switch
        {
            DeclarationContext.Style => IsValidProperty(declaration),
            DeclarationContext.FontFace => PropertyGrammar.MatchesDescriptor("@font-face", name, declaration.Value),
            DeclarationContext.Page => PropertyGrammar.MatchesDescriptor("@page", name, declaration.Value) || IsValidProperty(declaration),
            _ => false,
        };
    }

    private static bool IsValidProperty(CssDeclaration declaration)
        => declaration.Name.StartsWith("--", StringComparison.Ordinal) || PropertyRegistry.Parse(declaration).Any();

    private List<Entry> Entries
    {
        get
        {
            if (_entries is null)
            {
                _entries = [];
                foreach (var d in _original ?? [])
                {
                    SetRaw(d.Name.ToLowerInvariant(), SerializeComponentValues(d.Name, d.Value), d.Important, d.Value);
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
    public override CssomRule? ParentRule => Owner;

    internal CssomRule? Owner { get; set; }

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
            if (_context != DeclarationContext.FontFace)
            {
                return;
            }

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
            var canonical = CssValueSerializer.CanonicalizeDeclaration(key, value);
            if (canonical is null)
            {
                return; // invalid value — do nothing (spec step)
            }

            stored = canonical;
        }

        // A <urange> is checked on its text above, as its numeric tokens keep
        // no representation.
        var parsed = new CssParser($"{key}: {value}").ParseDeclarationList();
        if (parsed.Count == 0
            || (key != "unicode-range" && !IsValid(new CssDeclaration(key, parsed[0].Value, important))))
        {
            return;
        }

        SetRaw(key, stored, important, parsed[0].Value);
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
                if (IsValid(d))
                {
                    SetRaw(d.Name.ToLowerInvariant(), SerializeComponentValues(d.Name, d.Value), d.Important, d.Value);
                }
            }

            OnEdited();
        }
    }

    private static string SerializeComponentValues(string name, IReadOnlyList<CssComponentValue> values)
    {
        if (name.StartsWith("--", StringComparison.Ordinal))
        {
            return Cascade.ComputedStyle.SerializeCustomProperty(values);
        }

        // Reuse the canonical value serializer by reconstructing raw text and
        // re-tokenizing; falls back to the raw concatenation if canonicalization
        // rejects the value (e.g. stylesheet declarations we still want to expose).
        var raw = ComponentValuesToText(values);
        return CssValueSerializer.CanonicalizeDeclaration(name, raw) ?? raw.Trim();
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
        CssTokenValue token => CssomText.Token(token.Token),
        CssFunction function => $"{function.Name}({ComponentValuesToText(function.Values)})",
        CssSimpleBlock block => $"{BlockStart(block.StartToken)}{ComponentValuesToText(block.Values)}{BlockEnd(block.StartToken)}",
        _ => string.Empty,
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

    /// <summary>The media the sheet applies to; empty for all media.</summary>
    CssomMediaList Media { get; }

    /// <summary>The sheet that imports this one; null for a sheet that no rule imports.</summary>
    CssomStyleSheet? ParentStyleSheet { get; }
}

