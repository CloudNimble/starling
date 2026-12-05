using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Net;
using Starling.Net.Http;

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
}

internal static partial class WebXhrBindings
{
    private static readonly ILogger Log = NullLoggerFactory.Instance.CreateLogger(typeof(XhrBinding));

    private static partial JsValue XMLHttpRequestOpen(JsRealm realm, XhrRequest self, JsValue[] args)
    {
        IdlMarshal.RequireArguments(realm, args, 2, "XMLHttpRequest", "open");
        var method = IdlMarshal.ToDomString(realm, args[0]);
        var url = IdlMarshal.ToDomString(realm, args[1]);
        if (args.Length > 2 && !args[2].IsUndefined && !JsValue.ToBoolean(args[2]))
        {
            throw new JsThrow(realm.NewError(realm.ErrorPrototype, "Synchronous XMLHttpRequest is not supported"));
        }

        var wrapper = (XhrObject)IdlInterfaces.Wrap(realm, self).AsObject;
        self.Open(method, url, WindowBinding.UrlForDocumentOrNull(wrapper.Document));
        FireEvent(realm, wrapper, "readystatechange");
        return JsValue.Undefined;
    }

    private static partial JsValue XMLHttpRequestSetRequestHeader(JsRealm realm, XhrRequest self, JsObject wrapper, string name, string value)
    {
        try
        {
            if (!self.TrySetRequestHeader(name, value))
            {
                throw new JsThrow(realm.NewError(realm.ErrorPrototype, "setRequestHeader: state must be OPENED"));
            }
        }
        catch (InvalidHeaderException ex)
        {
            throw DomExceptionBinding.Throw(realm, "SyntaxError", ex.Message);
        }

        return JsValue.Undefined;
    }

    private static partial JsValue XMLHttpRequestSend(JsRealm realm, XhrRequest self, JsValue[] args)
    {
        if (!self.IsOpened)
        {
            throw new JsThrow(realm.NewError(realm.ErrorPrototype, "XHR.send: state must be OPENED"));
        }

        var wrapper = (XhrObject)IdlInterfaces.Wrap(realm, self).AsObject;
        SendImpl(wrapper.Runtime, wrapper.Client, wrapper, FetchBinding.PrepareBody(realm, IdlMarshal.Argument(args, 0))().Bytes);
        return JsValue.Undefined;
    }

    private static partial JsValue XMLHttpRequestAbort(JsRealm realm, XhrRequest self, JsObject wrapper)
    {
        var x = (XhrObject)wrapper;
        try
        {
            x.Cts?.Cancel();
        }
        catch (Exception ex)
        {
            XhrBindingLog.AbortCancelFailed(Log, ex);
        }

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

    private static void SendImpl(JsRuntime runtime, StarlingHttpClient client, XhrObject x, byte[] body)
    {
        var realm = runtime.Realm;
        var wire = x.Request.ToWire(body) is { } request ? FileApiBinding.WithBlobUrlEntry(realm, request) : null;
        if (wire is null)
        {
            x.Request.Fail();
            FireEvent(realm, x, "readystatechange");
            FireEvent(realm, x, "error");
            FireEvent(realm, x, "loadend");
            return;
        }

        x.Cts = new CancellationTokenSource();
        FireEvent(realm, x, "loadstart");

        // STARLING_DIAG_NET=1 — surface every XHR through the JS console so
        // page-level data flows (graphql calls and their status/size) are
        // observable from the browser MCP without instrumenting the page.
        var diagNet = Environment.GetEnvironmentVariable("STARLING_DIAG_NET") == "1";
        if (diagNet)
        {
            realm.ConsoleSink(ConsoleLevel.Info, $"[net:xhr] {x.Request.Method} {x.Request.RequestUrl}");
        }

        var pending = FetchBinding.TrackFetch(runtime);
        _ = Task.Run(async () =>
        {
            using var pendingFetch = pending;
            try
            {
                var result = await client.SendAsync(wire, x.Cts.Token).ConfigureAwait(false);
                realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                {
                    if (x.Request.Aborted)
                    {
                        return;
                    }

                    if (result.IsErr)
                    {
                        if (diagNet)
                        {
                            realm.ConsoleSink(ConsoleLevel.Warn,
                                $"[net:xhr] ERR {x.Request.Method} {x.Request.RequestUrl}: {result.Error}");
                        }

                        x.Request.Fail();
                        FireEvent(realm, x, "readystatechange");
                        FireEvent(realm, x, "error");
                        FireEvent(realm, x, "loadend");
                        return;
                    }
                    var resp = result.Value;
                    if (diagNet)
                    {
                        realm.ConsoleSink(ConsoleLevel.Info,
                            $"[net:xhr] {resp.StatusCode} {x.Request.Method} {x.Request.RequestUrl} ({resp.Body.Length} bytes)");
                    }

                    x.Request.Receive(resp, () => FireEvent(realm, x, "readystatechange"));
                    FireEvent(realm, x, "load");
                    FireEvent(realm, x, "loadend");
                }));
            }
            catch (Exception)
            {
                realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                {
                    if (x.Request.Aborted)
                    {
                        return;
                    }

                    x.Request.Fail();
                    FireEvent(realm, x, "readystatechange");
                    FireEvent(realm, x, "error");
                    FireEvent(realm, x, "loadend");
                }));
            }
        });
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
    [LoggerMessage(Level = LogLevel.Debug, Message = "XHR abort: CancellationTokenSource.Cancel() failed (best-effort)")]
    public static partial void AbortCancelFailed(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "XHR JSON response parse failed; returning null")]
    public static partial void JsonParseFailed(ILogger logger, Exception ex);
}
