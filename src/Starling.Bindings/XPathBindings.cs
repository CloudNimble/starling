// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.XPath;
using Starling.Js.Runtime;

namespace Starling.Bindings;

// The four escape hatches turn the script resolver into the engine's prefix lookup.
internal static partial class XPathBindings
{
    private static partial JsValue XPathEvaluatorCreateExpression(JsRealm realm, XPathEvaluator self, JsObject wrapper, string expression, XPathNSResolverAdapter? resolver) =>
        IdlInterfaces.Wrap(realm, XPathEvaluator.CreateExpression(expression, Lookup(resolver)));

    private static partial JsValue XPathEvaluatorEvaluate(JsRealm realm, XPathEvaluator self, JsObject wrapper, string expression, Node contextNode, XPathNSResolverAdapter? resolver, int type, XPathResult? result) =>
        IdlInterfaces.Wrap(realm, XPathEvaluator.Evaluate(expression, contextNode, Lookup(resolver), type, result));

    private static partial JsValue DocumentCreateExpression(JsRealm realm, Document self, JsObject wrapper, string expression, XPathNSResolverAdapter? resolver) =>
        IdlInterfaces.Wrap(realm, XPathEvaluator.CreateExpression(expression, Lookup(resolver)));

    private static partial JsValue DocumentEvaluate(JsRealm realm, Document self, JsObject wrapper, string expression, Node contextNode, XPathNSResolverAdapter? resolver, int type, XPathResult? result) =>
        IdlInterfaces.Wrap(realm, XPathEvaluator.Evaluate(expression, contextNode, Lookup(resolver), type, result));

    private static Func<string, string?>? Lookup(XPathNSResolverAdapter? resolver) =>
        resolver is null ? null : resolver.LookupNamespaceURI;
}
