// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class DomTreeBindings
{
    private static partial JsValue ElementSetAttribute(JsRealm realm, Element self, JsObject wrapper, string qualifiedName, string value)
    {
        self.SetAttribute(qualifiedName, value);
        NodeBindings.AfterReflectedAttributeSet(realm, self, qualifiedName);
        return JsValue.Undefined;
    }

}
