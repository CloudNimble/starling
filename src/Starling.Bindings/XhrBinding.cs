// SPDX-License-Identifier: Apache-2.0
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Common;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Net;
using Starling.Net.Fetch;
using Starling.Net.Http;
using Starling.Url;

namespace Starling.Bindings;

/// <summary>
/// B5-3 — Legacy <c>XMLHttpRequest</c> backed by <see cref="StarlingHttpClient"/>.
/// Google's bundles still use it heavily, so it's a first-class citizen even
/// though it sits behind fetch.
/// </summary>
/// <remarks>
/// <para><b>State machine.</b> UNSENT(0) → OPENED(1) on <c>open()</c>;
/// → HEADERS_RECEIVED(2) → LOADING(3) → DONE(4) on completion (we don't
/// stream chunks, so HEADERS_RECEIVED/LOADING are dispatched together with
/// DONE on the microtask drain).</para>
///
/// <para><b>Threading.</b> Same contract as fetch: the actual request runs on
/// the thread pool; readystate transitions enqueue microtasks. The host must
/// pump (<see cref="JsRuntime.DrainMicrotasks"/> or another script Run).</para>
///
/// <para><b>Fetch.</b> <c>send()</c> runs the Fetch Standard's fetch in CORS
/// mode, so cross-origin responses need CORS headers and redirects are
/// followed.</para>
///
/// <para><b>Simplifications.</b> Synchronous XHR (<c>async === false</c>)
/// throws. <c>responseXML</c> always null. <c>responseType = 'document'</c>
/// resolves the same as <c>'text'</c>. <c>overrideMimeType</c> is accepted
/// and ignored. <c>upload</c> object not implemented.</para>
/// </remarks>
public static class XhrBinding
{
    public static void Install(JsRuntime runtime, StarlingHttpClient client, Document document)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(document);

        var realm = runtime.Realm;
        if (realm.XmlHttpRequestConstructor is not null)
        {
            return;
        }

        WebXhrBindings.Install(realm);
        var ctor = IdlInterfaces.InterfaceObject(realm, "XMLHttpRequest");
        var proto = IdlInterfaces.ExistingPrototype(realm, "XMLHttpRequest");
        realm.XmlHttpRequestConstructor = ctor;
        realm.XmlHttpRequestPrototype = proto;
        IdlInterfaces.RegisterWrapper<XhrRequest>(realm, (prototype, request) =>
        {
            var wrapper = new XhrObject(prototype, request, runtime, client, document);
            EventTargetBinding.BindWrapper(wrapper, wrapper.HostTarget);
            return wrapper;
        });
        foreach (var name in new[] { "onreadystatechange", "onload", "onerror", "onabort", "onloadstart", "onloadend", "onprogress" })
        {
            proto.DefineOwnProperty(name, PropertyDescriptor.Data(JsValue.Null, true, true, true));
        }

        Generated.DeclarativeMembersGenerated.Install(realm, "XMLHttpRequest");
    }
}

internal sealed class XhrObject(JsObject prototype, XhrRequest request, JsRuntime runtime, StarlingHttpClient client, Document document)
    : IdlInterfaces.PlatformObject(runtime.Realm, prototype, request)
{
    public XhrRequest Request => (XhrRequest)Implementation;
    public JsRuntime Runtime { get; } = runtime;
    public StarlingHttpClient Client { get; } = client;
    public Document Document { get; } = document;
    public InMemoryEventTarget HostTarget { get; } = new();
    public CancellationTokenSource? Cts
    {
        get; set;
    }

    /// <summary>Terminates the fetch in progress, if any.</summary>
    public void Cancel()
    {
        var cts = Cts;
        Cts = null;
        cts?.Cancel();
    }
}

internal static partial class WebXhrBindings
{
    private static readonly ILogger Log = NullLoggerFactory.Instance.CreateLogger(typeof(XhrBinding));

    private static partial JsValue XMLHttpRequestOpen(JsRealm realm, XhrRequest self, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 2, "XMLHttpRequest", "open");
        var method = IdlMarshal.ToByteString(realm, args[0]);
        var url = IdlMarshal.ToUsvString(realm, args[1]);
        if (args.Length > 2 && !args[2].IsUndefined && !JsValue.ToBoolean(args[2]))
        {
            throw new JsThrow(realm.NewError(realm.ErrorPrototype, "Synchronous XMLHttpRequest is not supported"));
        }

        if (!FetchHeaderRules.IsMethod(method))
        {
            throw DomExceptionBinding.Throw(realm, "SyntaxError", $"'{method}' is not a valid HTTP method.");
        }

        if (FetchHeaderRules.IsForbiddenMethod(method))
        {
            throw DomExceptionBinding.Throw(realm, "SecurityError", $"'{method}' HTTP method is unsupported.");
        }

        var wrapper = (XhrObject)IdlInterfaces.Wrap(realm, self).AsObject;
        var baseUrl = WindowBinding.UrlForDocumentOrNull(wrapper.Document) is { } documentUrl && UrlParser.Parse(documentUrl) is { IsOk: true } b
            ? b.Value
            : null;
        var parsed = UrlParser.Parse(url, baseUrl) is { IsOk: true } p
            ? p.Value
            : throw DomExceptionBinding.Throw(realm, "SyntaxError", $"Failed to parse URL from {url}.");

        wrapper.Cancel();
        self.Open(FetchHeaderRules.NormalizeMethod(method), parsed);
        FireEvent(realm, wrapper, "readystatechange");
        return JsValue.Undefined;
    }

    private static partial JsValue XMLHttpRequestSetRequestHeader(JsRealm realm, XhrRequest self, JsObject wrapper, string name, string value)
    {
        try
        {
            if (!self.TrySetRequestHeader(name, value))
            {
                throw DomExceptionBinding.Throw(realm, "InvalidStateError", "The object's state must be OPENED.");
            }
        }
        catch (InvalidHeaderException ex)
        {
            throw DomExceptionBinding.Throw(realm, "SyntaxError", ex.Message);
        }

        return JsValue.Undefined;
    }

    private static partial JsValue GetXMLHttpRequestWithCredentials(JsRealm realm, XhrRequest self, JsObject wrapper) =>
        JsValue.Boolean(self.WithCredentials);

    private static partial void SetXMLHttpRequestWithCredentials(JsRealm realm, XhrRequest self, JsObject wrapper, JsValue value)
    {
        if (!self.TrySetWithCredentials(JsValue.ToBoolean(value)))
        {
            throw DomExceptionBinding.Throw(realm, "InvalidStateError", "The value may only be set while the state is UNSENT or OPENED.");
        }
    }

    private static partial JsValue XMLHttpRequestSend(JsRealm realm, XhrRequest self, JsValue[] args)
    {
        var bodyValue = IdlMarshal.Argument(args, 0);
        if (!self.IsOpened || self.Sending)
        {
            throw DomExceptionBinding.Throw(realm, "InvalidStateError", "The object's state must be OPENED.");
        }

        ReadOnlyMemory<byte>? body = null;
        if (self.Method is not ("GET" or "HEAD") && !bodyValue.IsNullish)
        {
            var (bytes, type) = FetchBinding.PrepareBody(realm, bodyValue)();
            body = bytes;
            if (type is not null && !self.RequestHeaders.Contains("Content-Type"))
            {
                self.RequestHeaders.Set("Content-Type", type);
            }
        }

        self.TryStartSend();
        var wrapper = (XhrObject)IdlInterfaces.Wrap(realm, self).AsObject;
        SendImpl(wrapper, body);
        return JsValue.Undefined;
    }

    private static partial JsValue XMLHttpRequestAbort(JsRealm realm, XhrRequest self, JsObject wrapper)
    {
        var x = (XhrObject)wrapper;
        x.Cancel();
        if (self.Abort())
        {
            FireEvent(realm, x, "readystatechange");
            FireEvent(realm, x, "abort");
            FireEvent(realm, x, "loadend");
        }

        return JsValue.Undefined;
    }

    private static partial JsValue GetXMLHttpRequestResponseType(JsRealm realm, XhrRequest self, JsObject wrapper) => JsValue.String(self.ResponseType);
    private static partial void SetXMLHttpRequestResponseType(JsRealm realm, XhrRequest self, JsObject wrapper, JsValue value) => self.ResponseType = IdlMarshal.ToDomString(realm, value);
    private static partial JsValue XMLHttpRequestResponseXML(JsRealm realm, XhrRequest self, JsObject wrapper) => JsValue.Null;
    private static partial JsValue XMLHttpRequestResponse(JsRealm realm, XhrRequest self, JsObject wrapper) => self.ResponseType switch
    {
        "json" => SafeJsonParse(realm, self.ResponseText),
        "arraybuffer" => JsValue.Object(Js.Intrinsics.ArrayBufferCtor.FromBytes(realm, self.ResponseBytes.Span)),
        _ => JsValue.String(self.ResponseText),
    };

    /// <summary>The fetch that <c>send()</c> starts: a CORS-mode request whose
    /// credentials follow <c>withCredentials</c>. The whole body arrives before
    /// the readystatechange events fire.</summary>
    private static void SendImpl(XhrObject x, ReadOnlyMemory<byte>? body)
    {
        var runtime = x.Runtime;
        var realm = runtime.Realm;
        var request = x.Request;
        var networkRequest = new NetworkRequest
        {
            Method = request.Method,
            Url = request.Url!,
            Headers = request.RequestHeaders.Clone(),
            Body = body,
            Origin = WebSocketBinding.DocumentOrigin(realm, x.Document),
            Referrer = UrlParser.Parse(WindowBinding.UrlFor(realm, x.Document)) is { IsOk: true } documentUrl ? documentUrl.Value : null,
            ReferrerPolicy = ReferrerPolicy.Unset,
            Mode = RequestMode.Cors,
            Credentials = request.WithCredentials ? RequestCredentials.Include : RequestCredentials.SameOrigin,
            Redirect = RequestRedirect.Follow,
            Cache = RequestCache.Default,
            Integrity = "",
            UnsafeRequest = true,
        };

        var cts = new CancellationTokenSource();
        x.Cts = cts;
        FireEvent(realm, x, "loadstart");

        // STARLING_DIAG_NET=1 surfaces every XHR through the JS console.
        var diagNet = Environment.GetEnvironmentVariable("STARLING_DIAG_NET") == "1";
        if (diagNet)
        {
            realm.ConsoleSink(ConsoleLevel.Info, $"[net:xhr] {request.Method} {request.RequestUrl}");
        }

        var pending = FetchBinding.TrackFetch(runtime);
        _ = Task.Run(async () =>
        {
            using var pendingFetch = pending;
            Result<NetworkResponse, FetchFailure> result;
            byte[] bytes = [];
            try
            {
                result = await x.Client.FetchAsync(networkRequest, cts.Token).ConfigureAwait(false);
                if (result.IsOk && result.Value.Body is { } stream)
                {
                    await using var response = result.Value;
                    using var buffer = new MemoryStream();
                    await stream.CopyToAsync(buffer, cts.Token).ConfigureAwait(false);
                    bytes = buffer.ToArray();
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or HttpRequestException or ObjectDisposedException)
            {
                result = Result<NetworkResponse, FetchFailure>.Err(new FetchFailure(FetchFailureKind.Transport, ex.Message));
            }

            realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
            {
                if (request.Aborted || !ReferenceEquals(x.Cts, cts))
                {
                    return;
                }

                x.Cts = null;
                if (result.IsErr)
                {
                    if (result.Error.Kind == FetchFailureKind.Blocked)
                    {
                        realm.ConsoleSink(ConsoleLevel.Error, $"XMLHttpRequest cannot load {request.RequestUrl}. {result.Error.Message}");
                    }
                    else if (diagNet)
                    {
                        realm.ConsoleSink(ConsoleLevel.Warn, $"[net:xhr] ERR {request.Method} {request.RequestUrl}: {result.Error.Message}");
                    }

                    request.Fail();
                    FireEvent(realm, x, "readystatechange");
                    FireEvent(realm, x, "error");
                    FireEvent(realm, x, "loadend");
                    return;
                }

                var response = result.Value;
                if (diagNet)
                {
                    realm.ConsoleSink(ConsoleLevel.Info, $"[net:xhr] {response.Status} {request.Method} {request.RequestUrl} ({bytes.Length} bytes)");
                }

                request.Receive(response, bytes, () => FireEvent(realm, x, "readystatechange"));
                FireEvent(realm, x, "load");
                FireEvent(realm, x, "loadend");
            }));
        }, CancellationToken.None);
    }

    private static void FireEvent(JsRealm realm, XhrObject x, string type)
    {
        // Per-event on{type} handler.
        var handler = x.Get("on" + type);
        if (AbstractOperations.IsCallable(handler))
        {
            try
            {
                AbstractOperations.Call(realm.ActiveVm, handler, JsValue.Object(x), Array.Empty<JsValue>());
            }
            catch (JsThrow ex)
            {
                ErrorReporting.Report(realm, ex.Value, ex, "Uncaught (in XHR)");
            }
        }
        FireEventOnly(realm, x, type);
    }

    private static void FireEventOnly(JsRealm realm, XhrObject x, string type)
    {
        var ev = new Starling.Dom.Events.Event(type);
        x.HostTarget.DispatchEvent(ev);
    }

    private static JsValue SafeJsonParse(JsRealm realm, string text)
    {
        try
        {
            var json = realm.GlobalObject.Get("JSON");
            if (!json.IsObject)
            {
                return JsValue.Null;
            }

            var parse = json.AsObject.Get("parse");
            if (!AbstractOperations.IsCallable(parse))
            {
                return JsValue.Null;
            }

            return AbstractOperations.Call(realm.ActiveVm, parse, json, new[] { JsValue.String(text) });
        }
        catch (Exception ex)
        {
            XhrBindingLog.JsonParseFailed(Log, ex);
            return JsValue.Null;
        }
    }
}

internal static partial class XhrBindingLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "XHR JSON response parse failed; returning null")]
    public static partial void JsonParseFailed(ILogger logger, Exception ex);
}
