// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Js.Runtime;
using Starling.Net;
using Starling.Net.Http;

namespace Starling.Bindings;

internal static partial class WebFetchBindings
{
    private static partial FetchRequest ConstructRequest(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "Request", "constructor");
        return FetchBinding.BuildRequest(realm, args[0], IdlMarshal.Argument(args, 1), null);
    }

    private static partial FetchResponse ConstructResponse(JsRealm realm, JsValue[] args)
    {
        var body = FetchBinding.BodyToBytes(realm, IdlMarshal.Argument(args, 0), out var type);
        var init = IdlMarshal.Argument(args, 1);
        int status = 200;
        string statusText = "";
        HttpHeaders headers = new();
        if (init.IsObject)
        {
            var code = init.AsObject.Get("status");
            status = code.IsNumber ? (int)code.AsNumber : status;
            var text = init.AsObject.Get("statusText");
            statusText = text.IsString ? text.AsString : statusText;
            var values = init.AsObject.Get("headers");
            if (!values.IsNullish)
            {
                headers = HeadersBindings.FromInit(realm, values);
            }
        }

        if (type is not null && !headers.Has("content-type"))
        {
            headers.Set("content-type", type);
        }

        return new FetchResponse { Status = status, StatusText = statusText, Headers = headers, BodyBytes = body, Url = "", Redirected = false };
    }

    private static partial JsValue RequestSignal(JsRealm realm, FetchRequest self, JsObject wrapper) =>
        FetchBinding.Signal(self) is { } signal ? JsValue.Object(signal) : JsValue.Null;

    private static partial JsValue RequestMode(JsRealm realm, FetchRequest self, JsObject wrapper) => JsValue.String(self.Mode);
    private static partial JsValue RequestRedirect(JsRealm realm, FetchRequest self, JsObject wrapper) => JsValue.String(self.Redirect);
    private static partial JsValue RequestCredentials(JsRealm realm, FetchRequest self, JsObject wrapper) => JsValue.String(self.Credentials);
    private static partial JsValue ResponseType(JsRealm realm, FetchResponse self, JsObject wrapper) => JsValue.String(self.Type);

    private static partial JsValue ResponseBody(JsRealm realm, FetchResponse self, JsObject wrapper) => JsValue.Null;

    private static partial JsValue ResponseClone(JsRealm realm, FetchResponse self, JsObject wrapper) =>
        IdlInterfaces.Wrap(realm, self.TryClone() ?? throw new JsThrow(realm.NewTypeError("Body already consumed")));

    private static partial JsValue RequestText(JsRealm realm, FetchRequest self, JsObject wrapper) => Read(realm, self, Reader.Text);
    private static partial JsValue ResponseText(JsRealm realm, FetchResponse self, JsObject wrapper) => Read(realm, self, Reader.Text);
    private static partial JsValue RequestJson(JsRealm realm, FetchRequest self, JsObject wrapper) => Read(realm, self, Reader.Json);
    private static partial JsValue ResponseJson(JsRealm realm, FetchResponse self, JsObject wrapper) => Read(realm, self, Reader.Json);
    private static partial JsValue RequestBlob(JsRealm realm, FetchRequest self, JsObject wrapper) => Read(realm, self, Reader.Blob);
    private static partial JsValue ResponseBlob(JsRealm realm, FetchResponse self, JsObject wrapper) => Read(realm, self, Reader.Blob);
    private static partial JsValue RequestFormData(JsRealm realm, FetchRequest self, JsObject wrapper) => Read(realm, self, Reader.FormData);
    private static partial JsValue ResponseFormData(JsRealm realm, FetchResponse self, JsObject wrapper) => Read(realm, self, Reader.FormData);
    private static partial JsValue RequestArrayBuffer(JsRealm realm, FetchRequest self, JsObject wrapper) => Read(realm, self, Reader.ArrayBuffer);
    private static partial JsValue ResponseArrayBuffer(JsRealm realm, FetchResponse self, JsObject wrapper) => Read(realm, self, Reader.ArrayBuffer);

    private enum Reader
    {
        Text, Json, Blob, FormData, ArrayBuffer
    }

    private static JsValue Read(JsRealm realm, FetchMessage self, Reader reader)
    {
        if (!self.TryConsume())
        {
            return FetchBinding.RejectedPromise(realm, realm.NewTypeError("Body already consumed"));
        }

        try
        {
            var bytes = self.BodyBytes;
            var value = reader switch
            {
                Reader.Text => JsValue.String(Encoding.UTF8.GetString(bytes.Span)),
                Reader.ArrayBuffer => JsValue.Object(CoreWebApiBinding.NewArrayBuffer(realm, bytes.Span)),
                Reader.Blob => IdlInterfaces.Wrap(realm, new WebBlob(bytes, self is FetchResponse ? self.Headers.Get("content-type") ?? "" : "")),
                Reader.Json => ParseJson(realm, bytes.Span),
                Reader.FormData when self is not FetchResponse => throw new JsThrow(realm.NewTypeError("formData is only supported on Response")),
                Reader.FormData when ((FetchResponse)self).ReadFormData() is { } form => IdlInterfaces.Wrap(realm, form),
                Reader.FormData => throw new JsThrow(realm.NewTypeError("Response.formData only supports URL-encoded bodies")),
                _ => throw new InvalidOperationException(),
            };
            return FetchBinding.ResolvedPromise(realm, value);
        }
        catch (JsThrow ex)
        {
            return FetchBinding.RejectedPromise(realm, ex.Value);
        }
    }

    private static JsValue ParseJson(JsRealm realm, ReadOnlySpan<byte> bytes)
    {
        var json = realm.GlobalObject.Get("JSON");
        if (!json.IsObject)
        {
            throw new JsThrow(realm.NewTypeError("JSON not installed"));
        }

        var parse = json.AsObject.Get("parse");
        if (!AbstractOperations.IsCallable(parse))
        {
            throw new JsThrow(realm.NewTypeError("JSON.parse not callable"));
        }

        return AbstractOperations.Call(realm.ActiveVm, parse, json, [JsValue.String(Encoding.UTF8.GetString(bytes))]);
    }
}
