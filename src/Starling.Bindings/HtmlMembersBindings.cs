// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class HtmlMembersBindings
{
    private static partial JsValue GetHTMLScriptElementText(JsRealm realm, Element self, JsObject wrapper) =>
        IdlMarshal.WrapString(self.ChildText);

    private static partial void SetHTMLScriptElementText(JsRealm realm, Element self, JsObject wrapper, JsValue value) =>
        self.ChildText = TrustedTypeSinks.ScriptText(realm, self, "text", value, nullAsEmpty: false);

    // The CSSOM interfaces install on first use, as for document.styleSheets.
    private static partial JsValue ShadowRootStyleSheets(JsRealm realm, ShadowRoot self, JsObject wrapper)
    {
        CssomBindings.InstallWithStyleAttributes(realm);
        return IdlInterfaces.Wrap(realm, Starling.Css.Cssom.CssomStyleSheetList.For(self));
    }

    // The generator calls static operations only through escape hatches.
    private static partial JsValue HTMLScriptElementStaticSupports(JsRealm realm, string type) =>
        JsValue.Boolean(HtmlTextMembers.SupportsScriptType(type));

    // The variadic (Element or Text) argument has no generator conversion.
    private static partial JsValue HTMLSlotElementAssign(JsRealm realm, Element self, JsValue[] args)
    {
        var nodes = new Node[args.Length];
        for (var i = 0; i < args.Length; i++)
        {
            nodes[i] = DomWrappers.UnwrapNode(args[i]) is { } node && node is Element or Text
                ? node
                : throw new JsThrow(realm.NewTypeError($"Failed to execute 'assign' on 'HTMLSlotElement': parameter {i + 1} is not of type '(Element or Text)'."));
        }

        self.Assign(nodes);
        return JsValue.Undefined;
    }
}
