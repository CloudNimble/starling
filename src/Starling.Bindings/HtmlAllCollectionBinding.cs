// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// HTML §2.6.2.1 <c>HTMLAllCollection</c>. Its wrapper has [[IsHTMLDDA]], so
/// <c>typeof document.all</c> is "undefined" and it is falsy. The generator
/// has no union return types and no [[IsHTMLDDA]], so this installs it.
/// </summary>
internal static class HtmlAllCollectionBinding
{
    private static readonly IdlLegacyObject<HtmlAllCollection>.Indexed Properties = new(
        self => self.Length,
        (realm, self, index) => IdlMarshal.Wrap<Element>(realm, self.Item(index)),
        new(self => self.SupportedNames, (realm, self, name) => AllNamed(realm, self, name), Enumerable: false));

    internal static void Install(JsRealm realm)
    {
        var prototype = IdlInterfaces.Define<HtmlAllCollection>(realm, "HTMLAllCollection", null);
        IdlInterfaces.RegisterWrapper<HtmlAllCollection>(realm, (proto, self) =>
            new IdlLegacyObject<HtmlAllCollection>(realm, proto, self, Properties) { IsHTMLDDA = true });
        IdlInterfaces.Getter(realm, prototype, "length", thisValue =>
            JsValue.Number(IdlMarshal.Receiver<HtmlAllCollection>(realm, thisValue, "HTMLAllCollection", "length").Length));
        IdlInterfaces.Operation(realm, prototype, "namedItem", 1, (thisValue, args) =>
        {
            var self = IdlMarshal.Receiver<HtmlAllCollection>(realm, thisValue, "HTMLAllCollection", "namedItem");
            IdlMarshal.RequireArguments(realm, args, 1, "HTMLAllCollection", "namedItem");
            return AllNamed(realm, self, IdlMarshal.ToDomString(realm, args[0]));
        });
        IdlInterfaces.Operation(realm, prototype, "item", 0, (thisValue, args) =>
        {
            var self = IdlMarshal.Receiver<HtmlAllCollection>(realm, thisValue, "HTMLAllCollection", "item");
            if (args.Length == 0 || args[0].IsUndefined)
            {
                return JsValue.Null;
            }

            // HTML §2.6.2.1 "get the all-indexed or named element(s)".
            var nameOrIndex = IdlMarshal.ToDomString(realm, args[0]);
            if (JsArray.IsArrayIndex(nameOrIndex, out var index))
            {
                return index <= int.MaxValue ? IdlMarshal.Wrap<Element>(realm, self.Item((int)index)) : JsValue.Null;
            }

            return AllNamed(realm, self, nameOrIndex);
        });
        IdlInterfaces.ArrayValuesIterator(realm, prototype);
    }

    // HTML §2.6.2.1 "get the all-named element(s)": null for none, the element
    // for one, else a live HTMLCollection of all of them.
    private static JsValue AllNamed(JsRealm realm, HtmlAllCollection self, string name)
    {
        var matches = self.AllNamed(name);
        return matches.Count switch
        {
            0 => JsValue.Null,
            1 => IdlMarshal.Wrap<Element>(realm, matches[0]),
            _ => IdlMarshal.WrapHtmlCollection(realm, () => self.AllNamed(name)),
        };
    }
}
