// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Svg;
using Starling.Dom.Svg;
using Starling.Js.Runtime;

namespace Starling.Bindings;

// The SVG members that take a DOMMatrix2DInit dictionary or a Trusted Types
// union, which the generator converts neither of, and the style element's sheet.
internal static partial class SvgBindings
{
    private static partial JsValue GetSVGAnimatedStringBaseVal(JsRealm realm, SvgAnimatedString self, JsObject wrapper) =>
        IdlMarshal.WrapString(self.BaseVal);

    // The value lands in an attribute, so it passes that attribute's Trusted Types check.
    private static partial void SetSVGAnimatedStringBaseVal(JsRealm realm, SvgAnimatedString self, JsObject wrapper, JsValue value) =>
        self.BaseVal = TrustedTypeSinks.AttributeValue(realm, self.Element, self.AttributeLocalName, self.AttributeNamespace,
            TrustedTypeSinks.ToScriptUrlInput(realm, value));

    private static partial JsValue SVGSVGElementCreateSVGTransformFromMatrix(JsRealm realm, SvgSvgElement self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, self.CreateSVGTransformFromMatrix(GeometryBindings.ToMatrix2D(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue SVGTransformListCreateSVGTransformFromMatrix(JsRealm realm, SvgTransformList self, JsValue[] args) =>
        IdlInterfaces.Wrap(realm, SvgTransformList.CreateSVGTransformFromMatrix(GeometryBindings.ToMatrix2D(realm, IdlMarshal.Argument(args, 0))));

    private static partial JsValue SVGTransformSetMatrix(JsRealm realm, SvgTransform self, JsValue[] args)
    {
        self.SetMatrix(GeometryBindings.ToMatrix2D(realm, IdlMarshal.Argument(args, 0)));
        return JsValue.Undefined;
    }

    private static partial JsValue SVGStyleElementSheet(JsRealm realm, SvgStyleElement self, JsObject wrapper) =>
        CssomBinding.StyleElementSheetAccessor(realm, JsValue.Object(wrapper));

    private static partial JsValue GetSVGStyleElementDisabled(JsRealm realm, SvgStyleElement self, JsObject wrapper) =>
        CssomBinding.GetStyleElementDisabled(self);

    private static partial void SetSVGStyleElementDisabled(JsRealm realm, SvgStyleElement self, JsObject wrapper, JsValue value) =>
        CssomBinding.SetStyleElementDisabled(self, value);
}
