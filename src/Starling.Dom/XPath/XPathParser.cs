// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Dom.XPath;

/// <summary>Recursive-descent parser for the XPath 1.0 grammar (§2 and §3). Namespace prefixes
/// resolve while parsing, so an unresolvable prefix fails before any evaluation.</summary>
internal sealed class XPathParser
{
    private readonly string _text;
    private readonly List<XPathToken> _tokens;
    private readonly Func<string, string?>? _lookupNamespace;
    private readonly Dictionary<string, string> _resolved = new(StringComparer.Ordinal);
    private int _index;

    private XPathParser(string text, Func<string, string?>? lookupNamespace)
    {
        _text = text;
        _tokens = XPathLexer.Tokenize(text);
        _lookupNamespace = lookupNamespace;
    }

    /// <summary>Parses <paramref name="text"/> into an expression tree.</summary>
    /// <exception cref="DomException">"SyntaxError" for an invalid expression, or "NamespaceError"
    /// for a prefix that <paramref name="lookupNamespace"/> does not resolve.</exception>
    public static XPathExpr Parse(string text, Func<string, string?>? lookupNamespace)
    {
        var parser = new XPathParser(text, lookupNamespace);
        var expr = parser.ParseOr();
        if (parser.Current.Kind != XPathTokenKind.End)
        {
            throw parser.Invalid();
        }

        return expr;
    }

    private XPathToken Current => _tokens[_index];

    private XPathToken Advance() => _tokens[_index++];

    private bool Accept(XPathTokenKind kind)
    {
        if (Current.Kind != kind)
        {
            return false;
        }

        _index++;
        return true;
    }

    private void Expect(XPathTokenKind kind)
    {
        if (!Accept(kind))
        {
            throw Invalid();
        }
    }

    private DomException Invalid() => XPathLexer.Invalid(_text);

    // Each nested Expr (parentheses, predicates and function arguments) recurses through here. A
    // stack overflow cannot be caught and ends the host process, so deep nesting is a syntax error.
    // The limit follows the remaining stack, as the Starling JS parser's NestingGuard does.
    private XPathExpr ParseOr()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw DomException.Create("SyntaxError", "The XPath expression is nested too deeply.");
        }

        var first = ParseAnd();
        if (Current.Kind != XPathTokenKind.Or)
        {
            return first;
        }

        var operands = new List<XPathExpr> { first };
        while (Accept(XPathTokenKind.Or))
        {
            operands.Add(ParseAnd());
        }

        return new XPathOr([.. operands]);
    }

    private XPathExpr ParseAnd()
    {
        var first = ParseEquality();
        if (Current.Kind != XPathTokenKind.And)
        {
            return first;
        }

        var operands = new List<XPathExpr> { first };
        while (Accept(XPathTokenKind.And))
        {
            operands.Add(ParseEquality());
        }

        return new XPathAnd([.. operands]);
    }

    private XPathExpr ParseEquality()
    {
        var first = ParseRelational();
        List<XPathOperand<XPathComparison>>? rest = null;
        while (Current.Kind is XPathTokenKind.Equal or XPathTokenKind.NotEqual)
        {
            var op = Advance().Kind == XPathTokenKind.Equal ? XPathComparison.Equal : XPathComparison.NotEqual;
            (rest ??= []).Add(new(op, ParseRelational()));
        }

        return rest is null ? first : new XPathCompare(first, [.. rest]);
    }

    private XPathExpr ParseRelational()
    {
        var first = ParseAdditive();
        List<XPathOperand<XPathComparison>>? rest = null;
        while (Current.Kind is XPathTokenKind.Less or XPathTokenKind.LessOrEqual or XPathTokenKind.Greater or XPathTokenKind.GreaterOrEqual)
        {
            var op = Advance().Kind switch
            {
                XPathTokenKind.Less => XPathComparison.Less,
                XPathTokenKind.LessOrEqual => XPathComparison.LessOrEqual,
                XPathTokenKind.Greater => XPathComparison.Greater,
                _ => XPathComparison.GreaterOrEqual,
            };
            (rest ??= []).Add(new(op, ParseAdditive()));
        }

        return rest is null ? first : new XPathCompare(first, [.. rest]);
    }

    private XPathExpr ParseAdditive()
    {
        var first = ParseMultiplicative();
        List<XPathOperand<XPathArithmetic>>? rest = null;
        while (Current.Kind is XPathTokenKind.Plus or XPathTokenKind.Minus)
        {
            var op = Advance().Kind == XPathTokenKind.Plus ? XPathArithmetic.Add : XPathArithmetic.Subtract;
            (rest ??= []).Add(new(op, ParseMultiplicative()));
        }

        return rest is null ? first : new XPathArithmeticExpr(first, [.. rest]);
    }

    private XPathExpr ParseMultiplicative()
    {
        var first = ParseUnary();
        List<XPathOperand<XPathArithmetic>>? rest = null;
        while (Current.Kind is XPathTokenKind.Multiply or XPathTokenKind.Div or XPathTokenKind.Mod)
        {
            var op = Advance().Kind switch
            {
                XPathTokenKind.Multiply => XPathArithmetic.Multiply,
                XPathTokenKind.Div => XPathArithmetic.Divide,
                _ => XPathArithmetic.Modulo,
            };
            (rest ??= []).Add(new(op, ParseUnary()));
        }

        return rest is null ? first : new XPathArithmeticExpr(first, [.. rest]);
    }

    // UnaryExpr ::= UnionExpr | '-' UnaryExpr. A run of minus signs is counted, not recursed.
    private XPathExpr ParseUnary()
    {
        int minus = 0;
        while (Accept(XPathTokenKind.Minus))
        {
            minus++;
        }

        var first = ParsePath();
        XPathExpr union = first;
        if (Current.Kind == XPathTokenKind.Pipe)
        {
            var operands = new List<XPathExpr> { first };
            while (Accept(XPathTokenKind.Pipe))
            {
                operands.Add(ParsePath());
            }

            union = new XPathUnion([.. operands]);
        }

        return minus == 0 ? union : new XPathNegate(union, negate: minus % 2 == 1);
    }

    private XPathExpr ParsePath()
    {
        if (Current.Kind is not (XPathTokenKind.Variable or XPathTokenKind.LeftParen or XPathTokenKind.Literal
            or XPathTokenKind.Number or XPathTokenKind.FunctionName))
        {
            return ParseLocationPath();
        }

        var primary = ParsePrimary();
        var predicates = ParsePredicates();
        var filter = predicates.Length == 0 ? primary : new XPathFilter(primary, predicates);
        if (Current.Kind is not (XPathTokenKind.Slash or XPathTokenKind.DoubleSlash))
        {
            return filter;
        }

        var steps = new List<XPathStep>();
        ParseRelativeSteps(steps, afterSeparator: true);
        return new XPathFilterPath(filter, [.. steps]);
    }

    private XPathExpr ParsePrimary()
    {
        var token = Advance();
        switch (token.Kind)
        {
            case XPathTokenKind.Literal:
                return new XPathLiteral(new XPathString(token.Name));
            case XPathTokenKind.Number:
                return new XPathLiteral(new XPathNumber(token.Number));
            case XPathTokenKind.LeftParen:
                {
                    var inner = ParseOr();
                    Expect(XPathTokenKind.RightParen);
                    return inner;
                }
            case XPathTokenKind.Variable:
                // The DOM XPath API has no way to bind variables, so every reference is unbound.
                throw Invalid();
            default:
                return ParseFunctionCall(token);
        }
    }

    private XPathFunctionCall ParseFunctionCall(XPathToken name)
    {
        Expect(XPathTokenKind.LeftParen);
        var arguments = new List<XPathExpr>();
        if (!Accept(XPathTokenKind.RightParen))
        {
            do
            {
                arguments.Add(ParseOr());
            }
            while (Accept(XPathTokenKind.Comma));

            Expect(XPathTokenKind.RightParen);
        }

        if (name.Prefix is not null)
        {
            ResolvePrefix(name.Prefix);
            throw Invalid();
        }

        if (!XPathFunctions.Library.TryGetValue(name.Name, out var function) || !function.Accepts(arguments.Count))
        {
            throw Invalid();
        }

        return new XPathFunctionCall(function, [.. arguments]);
    }

    private XPathExpr[] ParsePredicates()
    {
        List<XPathExpr>? predicates = null;
        while (Accept(XPathTokenKind.LeftBracket))
        {
            (predicates ??= []).Add(ParseOr());
            Expect(XPathTokenKind.RightBracket);
        }

        return predicates is null ? [] : [.. predicates];
    }

    private XPathLocationPath ParseLocationPath()
    {
        var steps = new List<XPathStep>();
        if (Current.Kind == XPathTokenKind.Slash)
        {
            Advance();
            if (StartsStep(Current.Kind))
            {
                ParseRelativeSteps(steps, afterSeparator: false);
            }

            return new XPathLocationPath(absolute: true, [.. steps]);
        }

        if (Current.Kind == XPathTokenKind.DoubleSlash)
        {
            ParseRelativeSteps(steps, afterSeparator: true);
            return new XPathLocationPath(absolute: true, [.. steps]);
        }

        if (!StartsStep(Current.Kind))
        {
            throw Invalid();
        }

        ParseRelativeSteps(steps, afterSeparator: false);
        return new XPathLocationPath(absolute: false, [.. steps]);
    }

    private static bool StartsStep(XPathTokenKind kind) =>
        kind is XPathTokenKind.AxisName or XPathTokenKind.At or XPathTokenKind.NameTest or XPathTokenKind.NodeType
            or XPathTokenKind.Dot or XPathTokenKind.DotDot;

    // RelativeLocationPath, optionally preceded by the '/' or '//' that joins it to what came before.
    private void ParseRelativeSteps(List<XPathStep> steps, bool afterSeparator)
    {
        if (afterSeparator)
        {
            ParseSeparator(steps);
        }

        steps.Add(ParseStep());
        while (Current.Kind is XPathTokenKind.Slash or XPathTokenKind.DoubleSlash)
        {
            ParseSeparator(steps);
            steps.Add(ParseStep());
        }
    }

    // §2.5: '//' abbreviates /descendant-or-self::node()/.
    private void ParseSeparator(List<XPathStep> steps)
    {
        if (Advance().Kind == XPathTokenKind.DoubleSlash)
        {
            steps.Add(new XPathStep(XPathAxis.DescendantOrSelf, new XPathNodeTest.AnyNode(), []));
        }
    }

    private XPathStep ParseStep()
    {
        if (Accept(XPathTokenKind.Dot))
        {
            return new XPathStep(XPathAxis.Self, new XPathNodeTest.AnyNode(), []);
        }

        if (Accept(XPathTokenKind.DotDot))
        {
            return new XPathStep(XPathAxis.Parent, new XPathNodeTest.AnyNode(), []);
        }

        var axis = XPathAxis.Child;
        if (Current.Kind == XPathTokenKind.AxisName)
        {
            axis = AxisFromName(Advance().Name);
            Expect(XPathTokenKind.ColonColon);
        }
        else if (Accept(XPathTokenKind.At))
        {
            axis = XPathAxis.Attribute;
        }

        var test = ParseNodeTest();
        return new XPathStep(axis, test, ParsePredicates());
    }

    private XPathAxis AxisFromName(string name) => name switch
    {
        "ancestor" => XPathAxis.Ancestor,
        "ancestor-or-self" => XPathAxis.AncestorOrSelf,
        "attribute" => XPathAxis.Attribute,
        "child" => XPathAxis.Child,
        "descendant" => XPathAxis.Descendant,
        "descendant-or-self" => XPathAxis.DescendantOrSelf,
        "following" => XPathAxis.Following,
        "following-sibling" => XPathAxis.FollowingSibling,
        "namespace" => XPathAxis.Namespace,
        "parent" => XPathAxis.Parent,
        "preceding" => XPathAxis.Preceding,
        "preceding-sibling" => XPathAxis.PrecedingSibling,
        "self" => XPathAxis.Self,
        _ => throw Invalid(),
    };

    private XPathNodeTest ParseNodeTest()
    {
        var token = Advance();
        if (token.Kind == XPathTokenKind.NameTest)
        {
            if (token.Prefix is null)
            {
                return token.Name == "*" ? new XPathNodeTest.AnyName() : new XPathNodeTest.QualifiedName(null, token.Name);
            }

            var uri = ResolvePrefix(token.Prefix);
            return token.Name == "*" ? new XPathNodeTest.AnyLocalName(uri) : new XPathNodeTest.QualifiedName(uri, token.Name);
        }

        if (token.Kind != XPathTokenKind.NodeType)
        {
            throw Invalid();
        }

        Expect(XPathTokenKind.LeftParen);
        if (token.Name == "processing-instruction" && Current.Kind == XPathTokenKind.Literal)
        {
            var target = Advance().Name;
            Expect(XPathTokenKind.RightParen);
            return new XPathNodeTest.ProcessingInstructionNode(target);
        }

        Expect(XPathTokenKind.RightParen);
        return token.Name switch
        {
            "comment" => new XPathNodeTest.CommentNode(),
            "text" => new XPathNodeTest.TextNode(),
            "processing-instruction" => new XPathNodeTest.ProcessingInstructionNode(null),
            _ => new XPathNodeTest.AnyNode(),
        };
    }

    private string ResolvePrefix(string prefix)
    {
        if (_resolved.TryGetValue(prefix, out var known))
        {
            return known;
        }

        var uri = _lookupNamespace?.Invoke(prefix)
            ?? throw DomException.Create("NamespaceError", $"The prefix '{prefix}' cannot be resolved to a namespace.");
        _resolved[prefix] = uri;
        return uri;
    }
}
