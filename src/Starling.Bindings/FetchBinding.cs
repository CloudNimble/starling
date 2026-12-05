using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Net;
using Starling.Net.Http;

namespace Starling.Bindings;

/// <summary>
/// B5-3 — installs the WHATWG Fetch surface (<c>fetch</c>, <c>Headers</c>,
/// <c>Request</c>, <c>Response</c>, <c>AbortController</c>, <c>AbortSignal</c>)
/// against a <see cref="StarlingHttpClient"/>.
/// </summary>
/// <remarks>
/// <para><b>Cross-thread completion contract.</b> The actual HTTP send runs on
/// a thread-pool task via <c>Task.Run</c>. On completion we enqueue a
/// resolve/reject job onto <see cref="JsRealm.Microtasks"/> — the queue is
/// now thread-safe (MicrotaskQueue.cs locks around Enqueue/Drain). The host
/// MUST periodically pump microtasks by either calling
/// <see cref="JsRuntime.DrainMicrotasks"/> or running another top-level
/// <see cref="JsVm.Run"/> (which drains automatically at the bottom). Tests
/// drive the pump synchronously after each fetch.</para>
///
/// <para><b>Simplifications.</b>
/// <list type="bullet">
///   <item>No <c>ReadableStream</c>: response bodies are buffered byte arrays.</item>
///   <item><c>response.formData()</c> supports URL-encoded bodies. Multipart parsing is still pending.</item>
///   <item><c>mode</c>, <c>credentials</c>, <c>cache</c> accepted but ignored.</item>
///   <item><c>redirect: "follow"</c> is the underlying client's default; <c>"manual"</c>
///   and <c>"error"</c> aren't actively distinguishable today — we accept all
///   three and document.</item>
/// </list></para>
/// </remarks>
public static class FetchBinding
{
    private static readonly ConditionalWeakTable<JsRuntime, PendingFetchCounter> PendingFetches = new();
    private static readonly ConditionalWeakTable<FetchRequest, AbortSignalObject> Signals = new();
    private static readonly ILogger Log = NullLoggerFactory.Instance.CreateLogger(typeof(FetchBinding));

    /// <summary>Install fetch + Headers + Request + Response + AbortController.
    /// Idempotent per realm.</summary>
    public static void Install(JsRuntime runtime, StarlingHttpClient client, Document document)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(document);

        var realm = runtime.Realm;
        if (realm.HeadersConstructor is not null)
        {
            return;
        }

        HeadersBindings.Install(realm);
        realm.HeadersConstructor = realm.GlobalObject.Get("Headers").AsObject;
        realm.HeadersPrototype = realm.HeadersConstructor.Get("prototype").AsObject;
        WebFetchBindings.Install(realm);
        realm.RequestConstructor = realm.GlobalObject.Get("Request").AsObject;
        realm.RequestPrototype = realm.RequestConstructor.Get("prototype").AsObject;
        realm.ResponseConstructor = realm.GlobalObject.Get("Response").AsObject;
        realm.ResponsePrototype = realm.ResponseConstructor.Get("prototype").AsObject;
        InstallFetch(runtime, client, document);
    }

    /// <summary>True while fetch, XMLHttpRequest, or an iframe load can still
    /// enqueue a completion in this runtime. A request stays counted until its
    /// completion has been queued, including rejection and cancellation.</summary>
    public static bool HasPendingFetches(JsRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        return PendingFetches.TryGetValue(runtime, out var counter) && counter.Count > 0;
    }

    private static void InstallFetch(JsRuntime runtime, StarlingHttpClient client, Document document)
    {
        var realm = runtime.Realm;
        var fetch = new JsNativeFunction(realm, "fetch", 1, (_, args) =>
        {
            try
            {
                var input = args.Length > 0 ? args[0] : JsValue.Undefined;
                var init = args.Length > 1 ? args[1] : JsValue.Undefined;
                var req = PrepareRequest(realm, input, init, document)();
                return StartFetch(runtime, client, req, document);
            }
            catch (JsThrow ex)
            {
                return RejectedPromise(realm, ex.Value);
            }
        }, isConstructor: false);

        realm.GlobalObject.DefineOwnProperty("fetch",
            PropertyDescriptor.Data(JsValue.Object(fetch), true, false, true));
    }

    /// <summary>Kick off the actual HTTP request on the thread pool and return
    /// a JS Promise that settles on the next microtask drain.</summary>
    private static JsValue StartFetch(JsRuntime runtime, StarlingHttpClient client, FetchRequest req, Document document)
    {
        var realm = runtime.Realm;
        return MakePromise(realm, (resolve, reject) =>
        {
            req.TryConsume();

            if (TryStartFileFetch(runtime, req, document, resolve, reject))
            {
                return;
            }

            // Build wire request synchronously to surface URL errors as rejections.
            var wire = req.ToWire();
            if (wire is null)
            {
                realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                    AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined, [realm.NewTypeError($"Invalid URL: {req.Url}")])));
                return;
            }

            // Wire AbortSignal -> CTS.
            var cts = new CancellationTokenSource();
            if (Signal(req) is { } sig)
            {
                if (sig.Aborted)
                {
                    realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                        AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined,
                            new[] { MakeAbortError(realm, sig.Reason) })));
                    return;
                }
                sig.Add(_ => { try { cts.Cancel(); } catch (Exception ex) { FetchBindingLog.AbortSignalCancelFailed(Log, ex); } });
            }

            // Dispatch on the thread pool; settle via microtask queue.
            var pending = TrackFetch(runtime);
            _ = Task.Run(async () =>
            {
                try
                {
                    var result = await client.SendAsync(wire, cts.Token).ConfigureAwait(false);
                    if (result.IsErr)
                    {
                        realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                        {
                            // If the signal aborted while the request was in flight,
                            // the SendAsync may surface as a generic transport error
                            // rather than throwing OperationCanceledException — route
                            // to AbortError in that case.
                            if (Signal(req) is { Aborted: true } sig2)
                            {
                                AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined,
                                    new[] { MakeAbortError(realm, sig2.Reason) });
                                return;
                            }
                            var err = realm.NewTypeError($"Failed to fetch: {result.Error}");
                            AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined, new[] { err });
                        }));
                        return;
                    }
                    var resp = result.Value;
                    realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                    {
                        var respObj = FetchResponse.FromWire(resp, wire.Url.ToString());
                        AbstractOperations.Call(realm.ActiveVm, resolve, JsValue.Undefined, new[] { IdlInterfaces.Wrap(realm, respObj) });
                    }));
                }
                catch (OperationCanceledException)
                {
                    realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                    {
                        var reason = Signal(req)?.Reason ?? MakeAbortError(realm, JsValue.Undefined);
                        AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined, new[] { reason });
                    }));
                }
                catch (Exception ex)
                {
                    realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                    {
                        var err = realm.NewTypeError($"Failed to fetch: {ex.Message}");
                        AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined, new[] { err });
                    }));
                }
                finally
                {
                    pending.Dispose();
                }
            });
        });
    }

    private static bool TryStartFileFetch(JsRuntime runtime, FetchRequest req, Document document, JsValue resolve, JsValue reject)
    {
        var realm = runtime.Realm;
        if (!Uri.TryCreate(req.Url, UriKind.Absolute, out var uri) || uri.Scheme != "file")
        {
            return false;
        }

        // Fetch §4.2 scheme fetch leaves file: URLs to the implementation. Only a
        // page that was itself loaded from a file may read local files; any
        // other origin gets a network error.
        if (!WindowBinding.UrlFor(realm, document).StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
            {
                var err = realm.NewTypeError($"Failed to fetch: {req.Url} is a local file and the page is not");
                AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined, new[] { err });
            }));
            return true;
        }

        if (!req.Method.Equals("GET", StringComparison.OrdinalIgnoreCase)
            && !req.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
        {
            realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
            {
                var err = realm.NewTypeError($"Failed to fetch: file URL only supports GET or HEAD ({req.Method})");
                AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined, new[] { err });
            }));
            return true;
        }

        var path = uri.LocalPath;
        var pending = TrackFetch(runtime);
        _ = Task.Run(async () =>
        {
            try
            {
                if (!File.Exists(path))
                {
                    realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                    {
                        var err = realm.NewTypeError($"Failed to fetch: File not found: {path}");
                        AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined, new[] { err });
                    }));
                    return;
                }

                var bytes = req.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)
                    ? Array.Empty<byte>()
                    : await File.ReadAllBytesAsync(path).ConfigureAwait(false);
                realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                {
                    var response = FetchResponse.FromFile(req.Url, path, bytes);
                    AbstractOperations.Call(realm.ActiveVm, resolve, JsValue.Undefined,
                        new[] { IdlInterfaces.Wrap(realm, response) });
                }));
            }
            catch (Exception ex)
            {
                realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
                {
                    var err = realm.NewTypeError($"Failed to fetch: {ex.Message}");
                    AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined, new[] { err });
                }));
            }
            finally
            {
                pending.Dispose();
            }
        });
        return true;
    }

    // =====================================================================
    // Building requests / responses
    // =====================================================================

    internal static Func<FetchRequest> PrepareRequest(JsRealm realm, JsValue input, JsValue init, Document document)
    {
        var existing = IdlInterfaces.Unwrap<FetchRequest>(input);
        string url = existing?.Url ?? IdlMarshal.ToUsvString(realm, input);
        var options = IdlMarshal.ToDictionary(realm, init, "RequestInit");
        JsValue Get(string name) => IdlMarshal.DictionaryMember(realm, options, name);

        var b = Get("body");
        var readBody = b.IsNullish ? null : PrepareBody(realm, b);
        var credentials = Get("credentials");
        var h = Get("headers");
        var fillHeaders = h.IsNullish ? null : HeadersBindings.Prepare(realm, h);
        var m = Get("method");
        string method = m.IsUndefined ? existing?.Method ?? "GET" : IdlMarshal.ToByteString(realm, m).ToUpperInvariant();
        var mode = Get("mode");
        var redirect = Get("redirect");
        var sig = Get("signal");
        var signal = sig.IsObject && sig.AsObject is AbortSignalObject s ? s : existing is null ? null : Signal(existing);

        return () =>
        {
            var headers = fillHeaders?.Invoke() ?? existing?.Headers.Clone() ?? new HttpHeaders();
            var body = existing?.BodyBytes ?? default;
            if (readBody is not null)
            {
                var (bytes, contentType) = readBody();
                body = bytes;
                if (contentType is not null && !headers.Has("content-type"))
                {
                    headers.Set("content-type", contentType);
                }
            }

            var request = new FetchRequest
            {
                Url = FetchRequest.ResolveUrl(url, NodeBindings.DocumentBaseUri(realm, document)),
                Method = method,
                Headers = headers,
                BodyBytes = body,
                Credentials = credentials.IsString ? credentials.AsString : existing?.Credentials ?? "same-origin",
                Mode = mode.IsString ? mode.AsString : existing?.Mode ?? "cors",
                Redirect = redirect.IsString ? redirect.AsString : existing?.Redirect ?? "follow",
            };
            if (signal is not null)
            {
                Signals.Add(request, signal);
            }
            return request;
        };
    }

    internal static AbortSignalObject? Signal(FetchRequest request) => Signals.TryGetValue(request, out var signal) ? signal : null;

    internal static Func<(byte[] Bytes, string? Type)> PrepareBody(JsRealm realm, JsValue body)
    {
        if (body.IsNullish)
        {
            return static () => ([], null);
        }

        if (IdlInterfaces.Unwrap<WebFormData>(body) is { } form)
        {
            return () => (form.SerializeMultipart(out var type), type);
        }

        if (IdlInterfaces.Unwrap<Url.UrlSearchParams>(body) is { } searchParams)
        {
            return () => (Encoding.UTF8.GetBytes(searchParams.Stringify()), "application/x-www-form-urlencoded;charset=UTF-8");
        }

        string? type = IdlInterfaces.Unwrap<WebBlob>(body) is { Type.Length: > 0 } blob ? blob.Type : null;
        var read = CoreWebApiBinding.PrepareBlobPart(realm, body);
        return () => (read(), type);
    }

    // =====================================================================
    // Promise helpers
    // =====================================================================

    internal static JsValue MakePromise(JsRealm realm, Action<JsValue, JsValue> executor)
    {
        if (realm.PromiseConstructor is null)
        {
            throw new InvalidOperationException("Promise not installed");
        }
        // Invoke the Promise constructor synchronously with a native executor
        // that captures resolve/reject. This routes through the existing
        // resolving-functions plumbing in PromiseCtor.
        var nativeExec = new JsNativeFunction(realm, "", 2, (_, fnArgs) =>
        {
            var resolve = fnArgs.Length > 0 ? fnArgs[0] : JsValue.Undefined;
            var reject = fnArgs.Length > 1 ? fnArgs[1] : JsValue.Undefined;
            executor(resolve, reject);
            return JsValue.Undefined;
        }, isConstructor: false);
        return AbstractOperations.Construct(realm.ActiveVm, JsValue.Object(realm.PromiseConstructor),
            new[] { JsValue.Object(nativeExec) });
    }

    internal static JsValue ResolvedPromise(JsRealm realm, JsValue value)
        => MakePromise(realm, (resolve, _) =>
            AbstractOperations.Call(realm.ActiveVm, resolve, JsValue.Undefined, new[] { value }));

    internal static JsValue RejectedPromise(JsRealm realm, JsValue reason)
        => MakePromise(realm, (_, reject) =>
            AbstractOperations.Call(realm.ActiveVm, reject, JsValue.Undefined, new[] { reason }));

    internal static JsValue MakeAbortError(JsRealm realm, JsValue reason)
    {
        if (!reason.IsUndefined)
        {
            return reason;
        }
        // The default abort reason is a real "AbortError" DOMException, so
        // signal.reason.constructor resolves to the realm's DOMException.
        return DomExceptionBinding.Make(realm, "AbortError", "The operation was aborted.");
    }

    // Register on the script thread before dispatching work. Release only
    // after publishing its completion to the runtime's microtask queue.
    internal static IDisposable TrackFetch(JsRuntime runtime)
    {
        var counter = PendingFetches.GetValue(runtime, static _ => new PendingFetchCounter());
        counter.Increment();
        return new PendingFetchScope(counter);
    }

    private sealed class PendingFetchCounter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Increment() => Interlocked.Increment(ref _count);

        public void Decrement() => Interlocked.Decrement(ref _count);
    }

    private readonly struct PendingFetchScope : IDisposable
    {
        private readonly PendingFetchCounter _counter;

        public PendingFetchScope(PendingFetchCounter counter) => _counter = counter;

        public void Dispose() => _counter.Decrement();
    }
}

// =========================================================================
// Backing types
// =========================================================================

internal static partial class FetchBindingLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "abort-signal CancellationTokenSource.Cancel() failed (best-effort)")]
    public static partial void AbortSignalCancelFailed(ILogger logger, Exception ex);
}
