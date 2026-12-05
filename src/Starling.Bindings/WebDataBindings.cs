// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;
using Starling.Net;

namespace Starling.Bindings;

internal static partial class WebDataBindings
{
    private static partial Func<WebBlob> ConstructBlob(JsRealm realm, JsValue[] args)
    {
        var source = IdlMarshal.Argument(args, 0);
        var bytes = source.IsUndefined ? null : CoreWebApiBinding.PrepareBlobParts(realm, source);
        string type = MimeType(realm, IdlMarshal.Argument(args, 1));
        return () => new WebBlob(bytes is null ? default : bytes(), WebBlob.NormalizeType(type));
    }

    private static partial Func<WebFile> ConstructFile(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 2, "File", "constructor");
        var bytes = CoreWebApiBinding.PrepareBlobParts(realm, args[0]);
        string name = IdlMarshal.ToUsvString(realm, args[1]);
        var options = IdlMarshal.Argument(args, 2);
        string type = MimeType(realm, options);
        var modified = IdlMarshal.DictionaryMember(realm, options.IsObject ? options.AsObject : null, "lastModified");
        long? timestamp = modified.IsUndefined ? null : (long)AbstractOperations.ToNumber(realm, modified);
        return () => new WebFile(bytes(), WebBlob.NormalizeType(type), name, timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    private static string MimeType(JsRealm realm, JsValue options)
    {
        var dictionary = IdlMarshal.ToDictionary(realm, options, "BlobPropertyBag");
        var type = IdlMarshal.DictionaryMember(realm, dictionary, "type");
        return type.IsUndefined ? "" : IdlMarshal.ToDomString(realm, type);
    }

    private static partial JsValue BlobSlice(JsRealm realm, WebBlob self, JsValue[] args)
    {
        var start = IdlMarshal.Argument(args, 0);
        var end = IdlMarshal.Argument(args, 1);
        var type = IdlMarshal.Argument(args, 2);
        return IdlInterfaces.Wrap(realm, self.Slice(start.IsUndefined ? 0 : (int)JsValue.ToNumber(start),
            end.IsUndefined ? self.Size : (int)JsValue.ToNumber(end), type.IsUndefined ? "" : IdlMarshal.ToDomString(realm, type)));
    }

    private static partial Func<WebFormData> ConstructFormData(JsRealm realm, JsValue[] args) => static () => new WebFormData();

    private static partial JsValue FormDataGet(JsRealm realm, WebFormData self, JsObject wrapper, string name) => Value(realm, self.Get(name));

    private static partial JsValue FormDataGetAll(JsRealm realm, WebFormData self, JsObject wrapper, string name)
    {
        var array = new JsArray(realm);
        foreach (var entry in self.GetAll(name))
        {
            array.Push(Value(realm, entry));
        }

        return JsValue.Object(array);
    }

    private static JsValue Value(JsRealm realm, WebFormData.Entry? entry) => entry switch
    {
        WebFormData.Entry.Binary binary => IdlInterfaces.Wrap(realm, binary.Value),
        WebFormData.Entry.Text text => JsValue.String(text.Value),
        null => JsValue.Null,
        _ => throw new InvalidOperationException(),
    };

    private static partial void InstallFormDataIterable(JsRealm realm, JsObject prototype)
    {
        EventTargetBinding.DefineMethod(realm, prototype, "forEach", (thisV, args) =>
        {
            var self = IdlMarshal.Receiver<WebFormData>(realm, thisV, "FormData", "forEach");
            if (args.Length == 0 || !AbstractOperations.IsCallable(args[0]))
            {
                throw new JsThrow(realm.NewTypeError("FormData.forEach requires a callable"));
            }

            foreach (var entry in self.Entries)
            {
                AbstractOperations.Call(realm.ActiveVm, args[0], IdlMarshal.Argument(args, 1), [Value(realm, entry), JsValue.String(entry.Name), thisV]);
            }

            return JsValue.Undefined;
        }, 1);

        foreach (var name in new[] { "entries", "keys", "values" })
        {
            EventTargetBinding.DefineMethod(realm, prototype, name, (thisV, _) =>
            {
                var array = new JsArray(realm);
                foreach (var entry in IdlMarshal.Receiver<WebFormData>(realm, thisV, "FormData", name).Entries)
                {
                    array.Push(name switch
                    {
                        "keys" => JsValue.String(entry.Name),
                        "values" => Value(realm, entry),
                        _ => JsValue.Object(new JsArray(realm, [JsValue.String(entry.Name), Value(realm, entry)])),
                    });
                }

                return IteratorIntrinsics.CreateArrayIterator(realm, JsValue.Object(array), ArrayIteratorKind.Value);
            }, 0);
        }

        prototype.DefineOwnProperty(SymbolCtor.Iterator, PropertyDescriptor.BuiltinMethod(prototype.Get("entries")));
    }
}
