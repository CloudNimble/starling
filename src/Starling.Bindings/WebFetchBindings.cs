// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;
using Starling.Net.Http;

namespace Starling.Bindings;

internal static partial class WebFetchBindings
{
    private static partial Func<FetchRequest> ConstructRequest(JsRealm realm, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 1, "Request", "constructor");
        return FetchBinding.PrepareRequest(realm, args[0], IdlMarshal.Argument(args, 1), WindowBinding.AssociatedDocument(realm));
    }

    private static partial Func<FetchResponse> ConstructResponse(JsRealm realm, JsValue[] args)
    {
        var readBody = FetchBinding.PrepareBody(realm, IdlMarshal.Argument(args, 0));
        var init = IdlMarshal.ToDictionary(realm, IdlMarshal.Argument(args, 1), "ResponseInit");
        var values = IdlMarshal.DictionaryMember(realm, init, "headers");
        var fillHeaders = HeadersBindings.Prepare(realm, values);
        var code = IdlMarshal.DictionaryMember(realm, init, "status");
        int status = code.IsUndefined ? 200 : IdlMarshal.ToUnsignedShort(realm, code);
        var text = IdlMarshal.DictionaryMember(realm, init, "statusText");
        string statusText = text.IsUndefined ? "" : IdlMarshal.ToByteString(realm, text);
        return () =>
        {
            var (body, type) = readBody();
            var headers = fillHeaders();
            if (type is not null && !headers.Has("content-type"))
            {
                headers.Set("content-type", type);
            }
            return new FetchResponse { Status = status, StatusText = statusText, Headers = headers, BodyBytes = body, Url = "", Redirected = false };
        };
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

    private static partial JsValue RequestJson(JsRealm realm, FetchRequest self, JsObject wrapper) => JsonObj.ParseText(realm, self.Text());
    private static partial JsValue ResponseJson(JsRealm realm, FetchResponse self, JsObject wrapper) => JsonObj.ParseText(realm, self.Text());
}
