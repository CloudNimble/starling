// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Html;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class DomParsingBindings
{
    private static partial JsValue DOMParserParseFromString(JsRealm realm, DomParser self, JsValue[] args)
    {
        var markup = IdlMarshal.ToDomString(realm, IdlMarshal.Argument(args, 0));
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

    // Web IDL overload resolution picks open(url, name, features) for three or
    // more arguments and open(unused1, unused2) otherwise.
    private static partial JsValue DocumentOpen(JsRealm realm, Document self, JsValue[] args)
    {
        if (args.Length < 3)
        {
            return IdlMarshal.Wrap(realm, self.Open());
        }

        IdlMarshal.ToUsvString(realm, args[0]);
        IdlMarshal.ToDomString(realm, args[1]);
        IdlMarshal.ToDomString(realm, args[2]);

        // HTML §8.4.1: a document that is not fully active throws. Otherwise
        // the window open steps run; Starling opens no new browsing contexts,
        // which the rules for choosing a navigable allow, so they return null.
        if (WindowBinding.ActiveRealm(realm, self) is null)
        {
            throw DomException.Create("InvalidAccessError", "The document is not fully active.");
        }

        return JsValue.Null;
    }

    private static partial JsValue DocumentWrite(JsRealm realm, Document self, JsValue[] args)
    {
        self.Write(DomStrings(realm, args), lineFeed: false);
        return JsValue.Undefined;
    }

    private static partial JsValue DocumentWriteln(JsRealm realm, Document self, JsValue[] args)
    {
        self.Write(DomStrings(realm, args), lineFeed: true);
        return JsValue.Undefined;
    }

    // Starling has no Trusted Types, so each (TrustedHTML or DOMString) value
    // converts as a DOMString.
    private static string[] DomStrings(JsRealm realm, JsValue[] args)
    {
        var strings = new string[args.Length];
        for (var i = 0; i < args.Length; i++)
        {
            strings[i] = IdlMarshal.ToDomString(realm, args[i]);
        }

        return strings;
    }
}
