// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>The HTML §6.12.2 <c>command</c> member of <c>HTMLButtonElement</c>,
/// and its <c>type</c>, whose Auto state depends on the command attributes.</summary>
internal static partial class CommandBindings
{
    private static partial JsValue GetHTMLButtonElementCommand(JsRealm realm, Element self, JsObject wrapper) =>
        JsValue.String(HtmlCommands.Command(self));

    private static partial void SetHTMLButtonElementCommand(JsRealm realm, Element self, JsObject wrapper, JsValue value) =>
        self.SetAttribute("command", IdlMarshal.ToDomString(realm, value));

    private static partial JsValue GetHTMLButtonElementType(JsRealm realm, Element self, JsObject wrapper) =>
        JsValue.String(HtmlFormControls.InputType(self));

    private static partial void SetHTMLButtonElementType(JsRealm realm, Element self, JsObject wrapper, JsValue value) =>
        self.SetAttribute("type", IdlMarshal.ToDomString(realm, value));
}
