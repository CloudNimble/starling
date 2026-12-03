// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// The escape hatches of <c>Generated/SelectionBindings.g.cs</c>: the members
/// that tools/Starling.IdlGen cannot bind to a typed member of an
/// implementation. Each one is listed in
/// <c>tools/Starling.IdlGen/Data/interface-bindings/selection.json</c>.
/// </summary>
internal static partial class SelectionBindings
{
    // Selection API §5: only a document with a browsing context has a selection.
    // The realm holds that association, not the Document.
    private static partial JsValue DocumentGetSelection(JsRealm realm, Document self, JsValue[] args) =>
        ReferenceEquals(WindowBinding.AssociatedDocument(realm), self)
            ? IdlInterfaces.Wrap(realm, self.Selection)
            : JsValue.Null;

    // Window has no implementation type. The realm holds its associated Document.
    private static partial JsValue WindowGetSelection(JsRealm realm, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, WindowBinding.AssociatedDocument(realm).Selection);

    // GetComposedRangesOptions holds ShadowRoot objects, which Starling does not
    // have. The result is always empty.
    private static partial JsValue SelectionGetComposedRanges(JsRealm realm, DomSelection self, JsValue[] args) =>
        NodeBindings.MakeArray(realm, []);
}
