// SPDX-License-Identifier: Apache-2.0
using Starling.Html;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class DomParsingBindings
{
    private static partial JsValue DOMParserParseFromString(JsRealm realm, DomParser self, JsValue[] args)
    {
        var markup = IdlInterfaces.Unwrap<Js.Hosting.TrustedHtml>(args[0])?.Data ?? IdlMarshal.ToDomString(realm, args[0]);
        var keyword = IdlMarshal.ToDomString(realm, IdlMarshal.Argument(args, 1));
        var type = DomParser.ParseType(keyword);
        if (type == DomParserSupportedType.Unknown)
        {
            throw new JsThrow(realm.NewTypeError($"'{keyword}' is not a valid value for enumeration DOMParserSupportedType."));
        }

        var document = DomParser.ParseFromString(markup, type);

        // The URL comes from the parser's relevant global, which can differ
        // from the realm of the method being called.
        var associated = self.AssociatedDocument;
        var parserRealm = WindowBinding.ActiveRealm(realm, associated) ?? realm;
        WindowBinding.SetParsedDocumentUrl(document, WindowBinding.UrlFor(parserRealm, associated));

        // HTML §8.5.1 creates a Document, never an XMLDocument.
        var wrapper = DomWrappers.Wrap(realm, document);
        if (realm.DocumentPrototype is { } documentPrototype)
        {
            wrapper.SetPrototypeOf(documentPrototype);
        }

        return JsValue.Object(wrapper);
    }
}
