// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class CollectionsBindings
{
    // DOM §7.1 "validation steps": a TypeError when the attribute defines no supported tokens.
    private static partial JsValue DOMTokenListSupports(JsRealm realm, DomTokenList self, JsObject wrapper, string @token) =>
        self.SupportedTokens is null
            ? throw new JsThrow(realm.NewTypeError("DOMTokenList.supports: the attribute defines no supported tokens"))
            : JsValue.Boolean(self.Supports(@token));

    private static partial void InstallDOMTokenListIterable(JsRealm realm, JsObject prototype)
    {
        void Iterator(string name, ArrayIteratorKind kind) => IdlInterfaces.Operation(realm, prototype, name, 0, (self, _) =>
        {
            var list = IdlMarshal.Receiver<DomTokenList>(realm, self, "DOMTokenList", name);
            return IteratorIntrinsics.CreateArrayIterator(realm, JsValue.Object(new JsArray(realm, list.Select(JsValue.String).ToArray())), kind);
        });
        Iterator("keys", ArrayIteratorKind.Key);
        Iterator("values", ArrayIteratorKind.Value);
        Iterator("entries", ArrayIteratorKind.KeyAndValue);
        prototype.DefineOwnProperty(SymbolCtor.Iterator, PropertyDescriptor.Data(prototype.Get("values"), writable: true, enumerable: false, configurable: true));
        IdlInterfaces.Operation(realm, prototype, "forEach", 1, (self, args) =>
        {
            var list = IdlMarshal.Receiver<DomTokenList>(realm, self, "DOMTokenList", "forEach");
            var callback = IdlMarshal.Argument(args, 0);
            if (AbstractOperations.IsCallable(callback))
            {
                for (int i = 0; i < list.Count; i++)
                {
                    AbstractOperations.Call(realm.ActiveVm, callback, IdlMarshal.Argument(args, 1), [JsValue.String(list[i]), JsValue.Number(i), self]);
                }
            }
            return JsValue.Undefined;
        });
    }
}
