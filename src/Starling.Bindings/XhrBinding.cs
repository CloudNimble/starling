using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Common;
using Starling.Dom;
using Starling.Dom.Events;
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
/// and ignored. <c>withCredentials</c> is absent because requests do not
/// apply a credentials mode. The body uploads and downloads in one piece, so
/// each direction reports one <c>progress</c> event.</para>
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
        IdlInterfaces.RegisterWrapper<XhrUpload>(realm, (prototype, upload) =>
        {
            var wrapper = new XhrUploadObject(realm, prototype, upload);
            EventTargetBinding.BindWrapper(wrapper, wrapper.HostTarget);
            return wrapper;
        });

        Generated.DeclarativeMembersGenerated.Install(realm, "XMLHttpRequestEventTarget");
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

    /// <summary>[XHR] the upload listener flag of the current send.</summary>
    public bool UploadListening { get; set; }

    /// <summary>When the current send started, for the timeout.</summary>
    public long SendStarted { get; set; }
}

internal sealed class XhrUploadObject(JsRealm realm, JsObject prototype, XhrUpload upload)
    : IdlInterfaces.PlatformObject(realm, prototype, upload)
{
    public InMemoryEventTarget HostTarget { get; } = new();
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
        FireEvent(wrapper, "readystatechange");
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
            RequestError(realm, x, "abort");
        }

        self.ResetAfterAbort();
        return JsValue.Undefined;
    }

    private static partial JsValue GetXMLHttpRequestTimeout(JsRealm realm, XhrRequest self, JsObject wrapper) =>
        JsValue.Number(unchecked((uint)self.Timeout));

    // [XHR] The timeout counts from the start of the send, even when set later.
    private static partial void SetXMLHttpRequestTimeout(JsRealm realm, XhrRequest self, JsObject wrapper, JsValue value)
    {
        self.Timeout = IdlMarshal.ToUnsignedLong(realm, value);
        var x = (XhrObject)wrapper;
        if (self.Sending && x.Cts is { } cts)
        {
            ScheduleTimeout(x, cts);
        }
    }

    private static void ScheduleTimeout(XhrObject x, CancellationTokenSource cts)
    {
        var timeout = unchecked((uint)x.Request.Timeout);
        if (timeout == 0)
        {
            cts.CancelAfter(Timeout.InfiniteTimeSpan);
            return;
        }

        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(x.SendStarted);
        var remaining = TimeSpan.FromMilliseconds(timeout) - elapsed;
        cts.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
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
        var request = x.Request;
        var wire = request.ToWire(body) is { } prepared ? FileApiBinding.WithBlobUrlEntry(realm, prepared) : null;
        request.BeginSend(body.Length);
        var upload = UploadTarget(realm, x);
        x.UploadListening = upload.HasListeners;
        if (wire is null)
        {
            RequestError(realm, x, "error");
            return;
        }

        var cts = new CancellationTokenSource();
        x.Cts = cts;
        x.SendStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        ScheduleTimeout(x, cts);
        FireProgress(x.HostTarget, "loadstart", 0, 0);
        if (!request.UploadComplete && x.UploadListening)
        {
            FireProgress(upload.Target, "loadstart", 0, request.RequestBodyLength);
        }

        // A loadstart listener can abort or reopen the request.
        if (!request.IsOpened || !request.Sending || !ReferenceEquals(x.Cts, cts))
        {
            return;
        }

        // STARLING_DIAG_NET=1 — surface every XHR through the JS console so
        // page-level data flows (graphql calls and their status/size) are
        // observable from the browser MCP without instrumenting the page.
        var diagNet = Environment.GetEnvironmentVariable("STARLING_DIAG_NET") == "1";
        if (diagNet)
        {
            realm.ConsoleSink(ConsoleLevel.Info, $"[net:xhr] {request.Method} {request.RequestUrl}");
        }

        var pending = FetchBinding.TrackFetch(runtime);
        _ = Task.Run(async () =>
        {
            using var pendingFetch = pending;
            Result<HttpResponse, NetworkError>? result = null;
            try
            {
                result = await client.SendAsync(wire, cts.Token).ConfigureAwait(false);
            }
            catch (Exception) when (cts.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                XhrBindingLog.SendFailed(Log, ex);
            }

            realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
            {
                if (!ReferenceEquals(x.Cts, cts) || request.Aborted)
                {
                    return;
                }

                // Only abort and the timeout cancel the token, and abort returned above.
                if (cts.IsCancellationRequested)
                {
                    RequestError(realm, x, "timeout");
                    return;
                }

                if (result is not { IsOk: true } ok)
                {
                    if (diagNet)
                    {
                        realm.ConsoleSink(ConsoleLevel.Warn, $"[net:xhr] ERR {request.Method} {request.RequestUrl}: {(result is { } failed ? failed.Error : "exception")}");
                    }

                    RequestError(realm, x, "error");
                    return;
                }

                var resp = ok.Value;
                if (diagNet)
                {
                    realm.ConsoleSink(ConsoleLevel.Info,
                        $"[net:xhr] {resp.StatusCode} {request.Method} {request.RequestUrl} ({resp.Body.Length} bytes)");
                }

                // [XHR] process request end-of-body.
                if (!request.UploadComplete)
                {
                    request.CompleteUpload();
                    if (x.UploadListening)
                    {
                        var length = request.RequestBodyLength;
                        FireProgress(upload.Target, "progress", length, length);
                        FireProgress(upload.Target, "load", length, length);
                        FireProgress(upload.Target, "loadend", length, length);
                    }
                }

                // [XHR] handle response end-of-body.
                double transmitted = 0;
                double total = 0;
                request.Receive(resp, () => FireEvent(x, "readystatechange"), () =>
                {
                    transmitted = request.ResponseBytes.Length;
                    total = request.ResponseLength;
                    FireProgress(x.HostTarget, "progress", transmitted, total);
                });
                FireProgress(x.HostTarget, "load", transmitted, total);
                FireProgress(x.HostTarget, "loadend", transmitted, total);
            }));
        });
    }

    /// <summary>[XHR] the request error steps for <paramref name="type"/>
    /// (<c>error</c>, <c>abort</c> or <c>timeout</c>).</summary>
    private static void RequestError(JsRealm realm, XhrObject x, string type)
    {
        var uploadPending = !x.Request.UploadComplete;
        x.Request.Fail();
        FireEvent(x, "readystatechange");
        if (uploadPending && x.UploadListening)
        {
            var upload = UploadTarget(realm, x).Target;
            FireProgress(upload, type, 0, 0);
            FireProgress(upload, "loadend", 0, 0);
        }

        FireProgress(x.HostTarget, type, 0, 0);
        FireProgress(x.HostTarget, "loadend", 0, 0);
    }

    private static (InMemoryEventTarget Target, bool HasListeners) UploadTarget(JsRealm realm, XhrObject x)
    {
        var target = ((XhrUploadObject)IdlInterfaces.Wrap(realm, x.Request.Upload).AsObject).HostTarget;
        return (target, target.ListenersSnapshot().Any(listener => !listener.Removed));
    }

    private static void FireEvent(XhrObject x, string type) =>
        x.HostTarget.DispatchEvent(new Event(type) { IsTrusted = true });

    // [XHR] "fire a progress event": lengthComputable is whether the total is known.
    private static void FireProgress(EventTarget target, string type, double loaded, double total) =>
        target.DispatchEvent(new ProgressEvent(type)
        {
            IsTrusted = true,
            Loaded = loaded,
            Total = total,
            LengthComputable = total != 0,
        });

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

    [LoggerMessage(Level = LogLevel.Debug, Message = "XHR send failed")]
    public static partial void SendFailed(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "XHR JSON response parse failed; returning null")]
    public static partial void JsonParseFailed(ILogger logger, Exception ex);
}
