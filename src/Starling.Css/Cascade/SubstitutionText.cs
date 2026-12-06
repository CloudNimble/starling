// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Css.Parser;
using Starling.Css.Tokenizer;
using Starling.Css.Values;

namespace Starling.Css.Cascade;

/// <summary>
/// The text of a custom property value after <c>var()</c> substitution. The
/// authored text around each reference and the text of each substituted value
/// keep their comments and white space, and an empty comment separates two
/// pieces whose edge tokens would otherwise tokenize as one (CSS Syntax 3 §9).
/// </summary>
internal static class SubstitutionText
{
    /// <summary>
    /// <paramref name="source"/> with each <c>var()</c> replaced by the text of
    /// the value <paramref name="values"/> holds for its name, or by its
    /// fallback when <paramref name="values"/> holds none. Null when a
    /// reference has neither, or when the text has another substitution
    /// function.
    /// </summary>
    public static string? Substitute(string source, IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>?> values)
    {
        var output = new StringBuilder(source.Length);
        return TryAppend(source, values, output) ? output.ToString() : null;
    }

    private static bool TryAppend(
        string source,
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>?> values,
        StringBuilder output)
    {
        var tokens = CssTokenizer.TokenizeWithOffsets(source);
        var text = tokens.Source;
        var copied = 0;
        for (var i = 0; i < tokens.Count && tokens[i].Type != CssTokenType.Eof; i++)
        {
            if (tokens[i].Type != CssTokenType.Function || !CssValueParser.IsSubstitutionFunction(tokens[i].Value))
            {
                continue;
            }

            if (!tokens[i].Value.Equals("var", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var close = MatchingClose(tokens, i);
            Append(output, text[copied..tokens.Start(i)]);
            if (!TryAppendReference(tokens, i, close, values, output))
            {
                return false;
            }

            copied = close < tokens.Count - 1 ? tokens.Start(close + 1) : text.Length;
            i = close;
        }

        Append(output, text[copied..]);
        return true;
    }

    private static bool TryAppendReference(
        CssTokenList tokens,
        int function,
        int close,
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>?> values,
        StringBuilder output)
    {
        var name = function + 1;
        while (name < close && tokens[name].Type == CssTokenType.Whitespace)
        {
            name++;
        }

        if (name < close && tokens[name].Type == CssTokenType.Ident
            && values.TryGetValue(tokens[name].Value, out var value) && value is not null)
        {
            Append(output, value is SourcedComponentValues sourced ? sourced.Text : ComputedStyle.SerializeCustomProperty(value).Trim());
            return true;
        }

        var comma = name;
        while (comma < close && tokens[comma].Type != CssTokenType.Comma)
        {
            comma = tokens[comma].Type is CssTokenType.Function or CssTokenType.LeftParen or CssTokenType.LeftSquare or CssTokenType.LeftBrace
                ? MatchingClose(tokens, comma) + 1
                : comma + 1;
        }

        if (comma >= close)
        {
            return false;
        }

        var fallback = tokens.Source[tokens.Start(comma + 1)..tokens.Start(close)].Trim();
        var substituted = new StringBuilder(fallback.Length);
        if (!TryAppend(fallback, values, substituted))
        {
            return false;
        }

        Append(output, substituted.ToString());
        return true;
    }

    // The index of the token that closes the block or function opened at
    // `open`, or the last token before EOF when the source leaves it open.
    private static int MatchingClose(CssTokenList tokens, int open)
    {
        var depth = 0;
        for (var i = open; i < tokens.Count; i++)
        {
            switch (tokens[i].Type)
            {
                case CssTokenType.Function or CssTokenType.LeftParen or CssTokenType.LeftSquare or CssTokenType.LeftBrace:
                    depth++;
                    break;
                case CssTokenType.RightParen or CssTokenType.RightSquare or CssTokenType.RightBrace:
                    if (--depth == 0)
                    {
                        return i;
                    }

                    break;
                case CssTokenType.Eof:
                    return i - 1;
            }
        }

        return tokens.Count - 1;
    }

    private static void Append(StringBuilder output, string piece)
    {
        if (piece.Length == 0)
        {
            return;
        }

        if (output.Length > 0 && LastToken(output.ToString()) is { } last && FirstToken(piece) is { } first && NeedsComment(last, first))
        {
            output.Append("/**/");
        }

        output.Append(piece);
    }

    private static CssToken? FirstToken(string text)
    {
        var token = new CssTokenizer(text).NextToken();
        return token.Type is CssTokenType.Eof or CssTokenType.Whitespace ? null : token;
    }

    private static CssToken? LastToken(string text)
    {
        var tokens = CssTokenizer.Tokenize(text);
        var last = tokens.Count >= 2 ? tokens[^2] : default;
        return tokens.Count >= 2 && last.Type != CssTokenType.Whitespace ? last : null;
    }

    // CSS Syntax 3 §9: the pairs of adjacent tokens that need a comment
    // between them to serialize as two tokens.
    internal static bool NeedsComment(CssToken first, CssToken second)
    {
        var name = second.Type is CssTokenType.Ident or CssTokenType.Function or CssTokenType.Url or CssTokenType.BadUrl;
        var numeric = second.Type is CssTokenType.Number or CssTokenType.Percentage or CssTokenType.Dimension;
        var hyphen = second is { Type: CssTokenType.Delim, Delimiter: '-' };
        var cdc = second.Type == CssTokenType.Cdc;
        return first.Type switch
        {
            CssTokenType.Ident => name || hyphen || numeric || cdc || second.Type == CssTokenType.LeftParen,
            CssTokenType.AtKeyword or CssTokenType.Hash or CssTokenType.Dimension => name || hyphen || numeric || cdc,
            CssTokenType.Number => name || numeric || cdc || second is { Type: CssTokenType.Delim, Delimiter: '%' },
            CssTokenType.Delim => first.Delimiter switch
            {
                '#' or '-' => name || hyphen || numeric || cdc,
                '@' => name || hyphen || cdc,
                '.' or '+' => numeric,
                '/' => second is { Type: CssTokenType.Delim, Delimiter: '*' },
                _ => false,
            },
            _ => false,
        };
    }
}
