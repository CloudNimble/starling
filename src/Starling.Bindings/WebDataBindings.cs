// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;
using Starling.Net;

namespace Starling.Bindings;

internal static partial class WebDataBindings
{
    private static partial WebBlob ConstructBlob(JsRealm realm, JsValue[] args) =>
        new(CoreWebApiBinding.BytesFromBlobParts(realm, IdlMarshal.Argument(args, 0)), MimeType(IdlMarshal.Argument(args, 1)));

    private static partial WebFile ConstructFile(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 2, "File", "constructor");
        var bytes = CoreWebApiBinding.BytesFromBlobParts(realm, args[0]);
        var name = JsValue.ToStringValue(args[1]);
        var options = IdlMarshal.Argument(args, 2);
        var type = MimeType(options);
        var modified = options.IsObject ? options.AsObject.Get("lastModified") : JsValue.Undefined;
        return new WebFile(bytes, type, name, modified.IsNumber ? (long)modified.AsNumber : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    private static string MimeType(JsValue options)
    {
        var type = options.IsObject ? options.AsObject.Get("type") : JsValue.Undefined;
        return type.IsUndefined ? "" : WebBlob.NormalizeType(JsValue.ToStringValue(type));
    }

    private static partial JsValue BlobSlice(JsRealm realm, WebBlob self, JsValue[] args)
    {
        var start = IdlMarshal.Argument(args, 0);
        var end = IdlMarshal.Argument(args, 1);
        var type = IdlMarshal.Argument(args, 2);
        return IdlInterfaces.Wrap(realm, self.Slice(start.IsUndefined ? 0 : (int)JsValue.ToNumber(start),
            end.IsUndefined ? self.Size : (int)JsValue.ToNumber(end), type.IsUndefined ? "" : JsValue.ToStringValue(type)));
    }

    private static partial JsValue BlobText(JsRealm realm, WebBlob self, JsObject wrapper) =>
        FetchBinding.ResolvedPromise(realm, JsValue.String(self.Text()));

    private static partial JsValue BlobArrayBuffer(JsRealm realm, WebBlob self, JsObject wrapper) =>
        FetchBinding.ResolvedPromise(realm, JsValue.Object(CoreWebApiBinding.NewArrayBuffer(realm, self.Bytes.Span)));

    private static partial WebFormData ConstructFormData(JsRealm realm, JsValue[] args) => new();

    private static partial JsValue FormDataAppend(JsRealm realm, WebFormData self, JsValue[] args)
    {
        self.Append(Entry(args));
        return JsValue.Undefined;
    }

    private static partial JsValue FormDataSet(JsRealm realm, WebFormData self, JsValue[] args)
    {
        self.Set(Entry(args));
        return JsValue.Undefined;
    }

    private static WebFormData.Entry Entry(JsValue[] args)
    {
        var name = args.Length == 0 ? "" : JsValue.ToStringValue(args[0]);
        var value = IdlMarshal.Argument(args, 1);
        if (IdlInterfaces.Unwrap<WebBlob>(value) is { } blob)
        {
            var filename = IdlMarshal.Argument(args, 2);
            return new WebFormData.Entry.Binary(name, blob, filename.IsUndefined ? (blob as WebFile)?.Name ?? "blob" : JsValue.ToStringValue(filename));
        }

        return new WebFormData.Entry.Text(name, JsValue.ToStringValue(value));
    }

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
