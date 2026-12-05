// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.XPath;

/// <summary>DOM XPath <c>XPathExpression</c>: a parsed XPath 1.0 expression with its namespace
/// prefixes already resolved.</summary>
public sealed class XPathExpression
{
    private readonly XPathExpr _expr;

    private XPathExpression(XPathExpr expr) => _expr = expr;

    /// <summary>Parses <paramref name="expression"/>. <paramref name="lookupNamespace"/> maps each
    /// prefix to a namespace URI or null. A null resolver resolves no prefix. Exceptions from the
    /// resolver propagate.</summary>
    /// <exception cref="DomException">"SyntaxError" for an invalid expression, including unknown
    /// functions and variable references, or "NamespaceError" for an unresolved prefix.</exception>
    public static XPathExpression Compile(string expression, Func<string, string?>? lookupNamespace) =>
        new(XPathParser.Parse(expression, lookupNamespace));

    /// <summary>Evaluates the expression with <paramref name="contextNode"/> as the context node,
    /// position 1 and size 1. Every call returns a new result.</summary>
    /// <param name="contextNode">Any node except a document type or document fragment.</param>
    /// <param name="type">An <see cref="XPathResult"/> type constant.</param>
    /// <param name="result">Ignored. The DOM allows reusing it, and Starling does not.</param>
    /// <exception cref="DomException">"NotSupportedError" for a document type or document fragment
    /// context node, or for an unknown result type.</exception>
    /// <exception cref="XPathTypeException">The value cannot convert to <paramref name="type"/>, or
    /// an operation in the expression needed a node-set and got another type.</exception>
    public XPathResult Evaluate(Node contextNode, int type, XPathResult? result)
    {
        if (contextNode is DocumentType or DocumentFragment)
        {
            throw DomException.Create("NotSupportedError", $"A {contextNode.NodeName} node is not a valid XPath context node.");
        }

        var value = _expr.Evaluate(new XPathContext(contextNode, 1, 1));
        return XPathResult.Create(value, type, contextNode);
    }
}
