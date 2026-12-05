// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.XPath;

/// <summary>DOM XPath <c>XPathEvaluator</c>. <see cref="Document"/> provides the same members
/// through <see cref="XPathDocumentMembers"/>.</summary>
public sealed class XPathEvaluator
{
    /// <summary>DOM §8 createNSResolver(nodeResolver): returns <paramref name="nodeResolver"/>.</summary>
    public Node CreateNSResolver(Node nodeResolver) => nodeResolver;

    /// <inheritdoc cref="XPathExpression.Compile"/>
    public static XPathExpression CreateExpression(string expression, Func<string, string?>? lookupNamespace) =>
        XPathExpression.Compile(expression, lookupNamespace);

    /// <summary>Compiles and evaluates <paramref name="expression"/> in one step.</summary>
    public static XPathResult Evaluate(string expression, Node contextNode, Func<string, string?>? lookupNamespace, int type, XPathResult? result) =>
        XPathExpression.Compile(expression, lookupNamespace).Evaluate(contextNode, type, result);
}

public static class XPathDocumentMembers
{
    extension(Document document)
    {
        /// <summary>DOM §8 createNSResolver(nodeResolver): returns <paramref name="nodeResolver"/>.</summary>
        public Node CreateNSResolver(Node nodeResolver) => nodeResolver;
    }
}
