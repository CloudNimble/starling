// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class CollectionsBindings
{
    private static partial JsValue NamedNodeMapSetNamedItem(JsRealm realm, NamedNodeMap self, JsObject wrapper, AttrNode @attr)
    {
        TrustedTypeSinks.CheckAttributeNode(realm, self.Owner, @attr);
        return IdlMarshal.Wrap<AttrNode>(realm, self.SetNamedItem(@attr));
    }

    private static partial JsValue NamedNodeMapSetNamedItemNS(JsRealm realm, NamedNodeMap self, JsObject wrapper, AttrNode @attr)
    {
        TrustedTypeSinks.CheckAttributeNode(realm, self.Owner, @attr);
        return IdlMarshal.Wrap<AttrNode>(realm, self.SetNamedItemNS(@attr));
    }

    // DOM §7.1 "validation steps": a TypeError when the attribute defines no supported tokens.
    private static partial JsValue DOMTokenListSupports(JsRealm realm, DomTokenList self, JsObject wrapper, string @token) =>
        self.SupportedTokens is null
            ? throw new JsThrow(realm.NewTypeError("DOMTokenList.supports: the attribute defines no supported tokens"))
            : JsValue.Boolean(self.Supports(@token));
}
