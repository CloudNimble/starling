// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;

namespace Starling.Css.Properties;

/// <summary>A compiled value definition (CSS Values 4 §2).</summary>
internal abstract record GrammarNode;

/// <summary>A keyword, matched ASCII case-insensitively, or a number literal.</summary>
internal sealed record KeywordNode(string Keyword) : GrammarNode;

/// <summary>A literal comma, slash or other delimiter.</summary>
internal sealed record LiteralNode(char Literal) : GrammarNode;

/// <summary>A non-terminal <c>&lt;name&gt;</c> with an optional numeric range.</summary>
internal sealed record TypeNode(string Name, double Min, double Max) : GrammarNode;

/// <summary>A <c>&lt;custom-ident&gt;</c> that excludes the keywords of the
/// grammar it appears in (CSS Values 4 §4.2).</summary>
internal sealed record CustomIdentNode(System.Collections.Frozen.FrozenSet<string> Excluded) : GrammarNode;

/// <summary>A reference to a property's grammar, <c>&lt;'name'&gt;</c>.</summary>
internal sealed record PropertyNode(string Property) : GrammarNode;

/// <summary>A function <c>name( arguments )</c>.</summary>
internal sealed record FunctionNode(string Name, GrammarNode Arguments) : GrammarNode;

/// <summary>A simple block such as <c>'[' … ']'</c>.</summary>
internal sealed record BlockNode(char Open, GrammarNode Content) : GrammarNode;

/// <summary>Juxtaposed terms, matched in order.</summary>
internal sealed record SequenceNode(GrammarNode[] Items) : GrammarNode;

/// <summary><c>&amp;&amp;</c>: every term, in any order.</summary>
internal sealed record AllOfNode(GrammarNode[] Items) : GrammarNode;

/// <summary><c>||</c>: one or more terms, in any order.</summary>
internal sealed record AnyOfNode(GrammarNode[] Items) : GrammarNode;

/// <summary><c>|</c>: exactly one term.</summary>
internal sealed record ChoiceNode(GrammarNode[] Items) : GrammarNode;

/// <summary>A multiplied term. <see cref="CommaSeparated"/> for <c>#</c>.</summary>
internal sealed record RepeatNode(GrammarNode Item, int Min, int Max, bool CommaSeparated) : GrammarNode;

/// <summary><c>!</c>: the group must consume at least one value.</summary>
internal sealed record NonEmptyNode(GrammarNode Item) : GrammarNode;

/// <summary>Compiles the value definition syntax of CSS Values 4 §2.</summary>
internal static class ValueGrammar
{
    public static GrammarNode Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var reader = new Reader(Tokenize(text));
        var node = reader.ParseChoice();
        if (!reader.AtEnd)
        {
            throw new FormatException($"Unexpected '{reader.Peek.Text}' in grammar: {text}");
        }

        return node;
    }

    private enum Kind
    {
        Keyword,
        Type,
        Function,
        Literal,
        QuotedLiteral,
        OpenBracket,
        CloseBracket,
        CloseParen,
        Bar,
        DoubleBar,
        DoubleAmpersand,
        Multiplier,
    }

    private readonly record struct Token(Kind Kind, string Text);

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            switch (c)
            {
                case '<':
                    {
                        var end = text.IndexOf('>', i);
                        tokens.Add(new Token(Kind.Type, text[(i + 1)..end].Trim()));
                        i = end + 1;
                        continue;
                    }

                case '\'':
                    {
                        var end = text.IndexOf('\'', i + 1);
                        tokens.Add(new Token(Kind.QuotedLiteral, text[(i + 1)..end]));
                        i = end + 1;
                        continue;
                    }

                case '[':
                    tokens.Add(new Token(Kind.OpenBracket, "["));
                    i++;
                    continue;
                case ']':
                    tokens.Add(new Token(Kind.CloseBracket, "]"));
                    i++;
                    continue;
                case ')':
                    tokens.Add(new Token(Kind.CloseParen, ")"));
                    i++;
                    continue;
                case '|' when i + 1 < text.Length && text[i + 1] == '|':
                    tokens.Add(new Token(Kind.DoubleBar, "||"));
                    i += 2;
                    continue;
                case '|':
                    tokens.Add(new Token(Kind.Bar, "|"));
                    i++;
                    continue;
                case '&' when i + 1 < text.Length && text[i + 1] == '&':
                    tokens.Add(new Token(Kind.DoubleAmpersand, "&&"));
                    i += 2;
                    continue;
                case '?' or '*' or '+' or '#' or '!':
                    tokens.Add(new Token(Kind.Multiplier, c.ToString()));
                    i++;
                    continue;
                case '{':
                    {
                        var end = text.IndexOf('}', i);
                        tokens.Add(new Token(Kind.Multiplier, text[i..(end + 1)]));
                        i = end + 1;
                        continue;
                    }
            }

            if (IsWordChar(c) || (c == '-' && i + 1 < text.Length && IsWordChar(text[i + 1])))
            {
                var start = i;
                i++;
                while (i < text.Length && (IsWordChar(text[i]) || text[i] == '-'))
                {
                    i++;
                }

                if (i < text.Length && text[i] == '(')
                {
                    tokens.Add(new Token(Kind.Function, text[start..i]));
                    i++;
                }
                else
                {
                    tokens.Add(new Token(Kind.Keyword, text[start..i]));
                }

                continue;
            }

            tokens.Add(new Token(Kind.Literal, c.ToString()));
            i++;
        }

        return tokens;
    }

    private static bool IsWordChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '.' || c > 0x7f;

    private sealed class Reader(List<Token> tokens)
    {
        private int _position;

        public bool AtEnd => _position >= tokens.Count;

        public Token Peek => tokens[_position];

        public GrammarNode ParseChoice()
        {
            var items = new List<GrammarNode> { ParseAnyOf() };
            while (!AtEnd && Peek.Kind == Kind.Bar)
            {
                _position++;
                items.Add(ParseAnyOf());
            }

            return items.Count == 1 ? items[0] : new ChoiceNode([.. items]);
        }

        private GrammarNode ParseAnyOf()
        {
            var items = new List<GrammarNode> { ParseAllOf() };
            while (!AtEnd && Peek.Kind == Kind.DoubleBar)
            {
                _position++;
                items.Add(ParseAllOf());
            }

            return items.Count == 1 ? items[0] : new AnyOfNode([.. items]);
        }

        private GrammarNode ParseAllOf()
        {
            var items = new List<GrammarNode> { ParseSequence() };
            while (!AtEnd && Peek.Kind == Kind.DoubleAmpersand)
            {
                _position++;
                items.Add(ParseSequence());
            }

            return items.Count == 1 ? items[0] : new AllOfNode([.. items]);
        }

        private GrammarNode ParseSequence()
        {
            var items = new List<GrammarNode>();
            while (!AtEnd && Peek.Kind is not (Kind.Bar or Kind.DoubleBar or Kind.DoubleAmpersand or Kind.CloseBracket or Kind.CloseParen)
                && !(Peek.Kind == Kind.QuotedLiteral && Peek.Text is "]" or ")"))
            {
                items.Add(ParseMultiplied());
            }

            if (items.Count == 0)
            {
                throw new FormatException("Empty grammar sequence.");
            }

            return items.Count == 1 ? items[0] : new SequenceNode([.. items]);
        }

        private GrammarNode ParseMultiplied()
        {
            var node = ParseAtom();
            while (!AtEnd && Peek.Kind == Kind.Multiplier)
            {
                var text = tokens[_position++].Text;
                node = text switch
                {
                    "?" => new RepeatNode(node, 0, 1, CommaSeparated: false),
                    "*" => new RepeatNode(node, 0, int.MaxValue, CommaSeparated: false),
                    "+" => new RepeatNode(node, 1, int.MaxValue, CommaSeparated: false),
                    "!" => new NonEmptyNode(node),
                    "#" when !AtEnd && Peek.Kind == Kind.Multiplier && Peek.Text.StartsWith('{') =>
                        Range(node, tokens[_position++].Text, commaSeparated: true),
                    "#" => new RepeatNode(node, 1, int.MaxValue, CommaSeparated: true),
                    _ => Range(node, text, commaSeparated: false),
                };
            }

            return node;
        }

        private static RepeatNode Range(GrammarNode node, string text, bool commaSeparated)
        {
            var body = text[1..^1];
            var comma = body.IndexOf(',');
            if (comma < 0)
            {
                var count = int.Parse(body, CultureInfo.InvariantCulture);
                return new RepeatNode(node, count, count, commaSeparated);
            }

            var min = int.Parse(body[..comma], CultureInfo.InvariantCulture);
            var maxText = body[(comma + 1)..].Trim();
            var max = maxText.Length == 0 ? int.MaxValue : int.Parse(maxText, CultureInfo.InvariantCulture);
            return new RepeatNode(node, min, max, commaSeparated);
        }

        private GrammarNode ParseAtom()
        {
            var token = tokens[_position++];
            switch (token.Kind)
            {
                case Kind.OpenBracket:
                    {
                        var inner = ParseChoice();
                        Expect(Kind.CloseBracket);
                        return inner;
                    }

                case Kind.Function:
                    {
                        var inner = !AtEnd && Peek.Kind == Kind.CloseParen ? new SequenceNode([]) : ParseChoice();
                        Expect(Kind.CloseParen);
                        return new FunctionNode(token.Text, inner);
                    }

                case Kind.QuotedLiteral when token.Text is "[" or "(" or "{":
                    {
                        var close = token.Text switch { "[" => "]", "(" => ")", _ => "}" };
                        var inner = ParseChoice();
                        if (AtEnd || tokens[_position].Kind != Kind.QuotedLiteral || tokens[_position].Text != close)
                        {
                            throw new FormatException($"Expected '{close}'.");
                        }

                        _position++;
                        return new BlockNode(token.Text[0], inner);
                    }

                case Kind.QuotedLiteral when token.Text.Length == 1 && !char.IsAsciiLetter(token.Text[0]):
                    return new LiteralNode(token.Text[0]);
                case Kind.QuotedLiteral:
                    return new KeywordNode(token.Text);
                case Kind.Literal:
                    return new LiteralNode(token.Text[0]);
                case Kind.Keyword:
                    return new KeywordNode(token.Text);
                case Kind.Type:
                    return ParseType(token.Text);
                default:
                    throw new FormatException($"Unexpected '{token.Text}' in grammar.");
            }
        }

        private void Expect(Kind kind)
        {
            if (AtEnd || tokens[_position].Kind != kind)
            {
                throw new FormatException($"Expected {kind}.");
            }

            _position++;
        }

        private static GrammarNode ParseType(string text)
        {
            if (text.StartsWith('\''))
            {
                return new PropertyNode(text.Trim('\''));
            }

            var bracket = text.IndexOf('[');
            if (bracket < 0)
            {
                return new TypeNode(text, double.NegativeInfinity, double.PositiveInfinity);
            }

            var name = text[..bracket].Trim();
            var range = text[(bracket + 1)..text.LastIndexOf(']')].Split(',');
            return new TypeNode(name, Bound(range[0]), Bound(range[1]));
        }

        private static double Bound(string text)
        {
            var trimmed = new StringBuilder();
            foreach (var c in text.Trim())
            {
                if (char.IsAsciiDigit(c) || c is '-' or '.' or '∞')
                {
                    trimmed.Append(c);
                }
            }

            return trimmed.ToString() switch
            {
                "∞" => double.PositiveInfinity,
                "-∞" => double.NegativeInfinity,
                var number => double.Parse(number, CultureInfo.InvariantCulture),
            };
        }
    }
}
