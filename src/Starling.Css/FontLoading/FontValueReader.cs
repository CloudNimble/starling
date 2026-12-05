// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Parser;
using Starling.Css.Tokenizer;

namespace Starling.Css.FontLoading;

/// <summary>Reads script-supplied CSS text as component values for the font
/// loading grammars, skipping whitespace.</summary>
internal sealed class FontValueReader
{
    // No font loading grammar nests blocks or functions more than two deep.
    // The CSS parser recurses once per level, so deeper input is rejected
    // before it reaches the parser.
    private const int MaxNesting = 8;

    private readonly IReadOnlyList<CssComponentValue> _values;
    private int _index;

    private FontValueReader(IReadOnlyList<CssComponentValue> values)
    {
        _values = values;
    }

    /// <summary>The component values of <paramref name="text"/>, or null when
    /// it nests deeper than any font grammar allows.</summary>
    public static IReadOnlyList<CssComponentValue>? Parse(string text)
    {
        var tokens = CssTokenizer.Tokenize(text);
        var depth = 0;
        foreach (var token in tokens)
        {
            switch (token.Type)
            {
                case CssTokenType.Function or CssTokenType.LeftParen or CssTokenType.LeftSquare or CssTokenType.LeftBrace:
                    if (++depth > MaxNesting)
                    {
                        return null;
                    }

                    break;
                case CssTokenType.RightParen or CssTokenType.RightSquare or CssTokenType.RightBrace:
                    depth = Math.Max(0, depth - 1);
                    break;
            }
        }

        return new CssParser(text, tokens).ParseComponentValueList();
    }

    public static FontValueReader? Create(string text) => Parse(text) is { } values ? new FontValueReader(values) : null;

    public static FontValueReader Over(IReadOnlyList<CssComponentValue> values) => new(values);

    public bool AtEnd => Peek() is null;

    public CssComponentValue? Peek()
    {
        var index = _index;
        return NextFrom(ref index);
    }

    public CssComponentValue? Next() => NextFrom(ref _index);

    public CssToken? PeekToken() => Peek() is CssTokenValue { Token: var token } ? token : null;

    /// <summary>Consumes the next value when it is an identifier equal to
    /// <paramref name="keyword"/>, ASCII case-insensitively.</summary>
    public bool TryKeyword(string keyword)
    {
        if (PeekToken() is { Type: CssTokenType.Ident } token && token.Value.Equals(keyword, StringComparison.OrdinalIgnoreCase))
        {
            Next();
            return true;
        }

        return false;
    }

    public bool TryComma()
    {
        if (PeekToken() is { Type: CssTokenType.Comma })
        {
            Next();
            return true;
        }

        return false;
    }

    /// <summary>Splits on top-level commas. An empty item makes the list invalid.</summary>
    public static List<IReadOnlyList<CssComponentValue>>? SplitCommas(IReadOnlyList<CssComponentValue> values)
    {
        var items = new List<IReadOnlyList<CssComponentValue>>();
        var current = new List<CssComponentValue>();
        foreach (var value in values)
        {
            if (value is CssTokenValue { Token.Type: CssTokenType.Comma })
            {
                if (!HasContent(current))
                {
                    return null;
                }

                items.Add(current);
                current = [];
                continue;
            }

            current.Add(value);
        }

        if (!HasContent(current))
        {
            return null;
        }

        items.Add(current);
        return items;
    }

    private static bool HasContent(List<CssComponentValue> values) =>
        values.Exists(v => v is not CssTokenValue { Token.Type: CssTokenType.Whitespace });

    private CssComponentValue? NextFrom(ref int index)
    {
        while (index < _values.Count)
        {
            var value = _values[index++];
            if (value is not CssTokenValue { Token.Type: CssTokenType.Whitespace })
            {
                return value;
            }
        }

        return null;
    }
}
