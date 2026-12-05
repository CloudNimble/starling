// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using System.Text;
using Starling.Bindings.Streams;
using Starling.Common;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Net.Csp;
using Starling.Net;
using Starling.Net.Fetch;
using Starling.Net.Http;
using Starling.Url;

namespace Starling.Bindings;

/// <summary>
/// Installs the Fetch Standard's <c>fetch()</c>, <c>Headers</c>, <c>Request</c>
/// and <c>Response</c> against a <see cref="StarlingHttpClient"/>.
/// </summary>
/// <remarks>
/// The network work runs on the thread pool. Its results reach script through
/// <see cref="JsRealm.Microtasks"/>, which is thread-safe; the host pumps it.
/// </remarks>
public static class FetchBinding
{
    private static readonly ConditionalWeakTable<JsRuntime, PendingFetchCounter> PendingFetches = new();
    private static readonly ConditionalWeakTable<JsRealm, Document> ClientDocuments = new();

    /// <summary>Install fetch, Headers, Request and Response. Idempotent per realm.</summary>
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

        ClientDocuments.AddOrUpdate(realm, document);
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

    /// <summary>The document whose URL is the base and the origin of this
    /// realm's requests: the page's document, or a worker's stand-in.</summary>
    internal static Document ClientDocument(JsRealm realm) =>
        ClientDocuments.TryGetValue(realm, out var document)
            ? document
            : throw new InvalidOperationException("FetchBinding.Install has not run for this realm.");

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
            JsValue.Object(Fetch(runtime, client, document, IdlMarshal.Argument(args, 0), IdlMarshal.Argument(args, 1))),
            isConstructor: false);

        realm.GlobalObject.DefineOwnProperty("fetch",
            EventTargetBinding.IdlOperationProperty(JsValue.Object(fetch)));
    }

    /// <summary>The <c>fetch(input, init)</c> method steps.</summary>
    private static JsPromise Fetch(JsRuntime runtime, StarlingHttpClient client, Document document, JsValue input, JsValue init)
    {
        var realm = runtime.Realm;
        var promise = StreamPromises.New(realm);
        FetchRequest request;
        try
        {
            request = WebFetchBindings.CreateRequest(realm, input, init, document);
        }
        catch (JsThrow ex)
        {
            StreamPromises.Reject(realm, promise, ex.Value);
            return promise;
        }

        var signal = WebFetchBindings.Signal(request);
        var requestBody = FetchBodies.Of(request);
        if (signal.Aborted)
        {
            requestBody?.Cancel(signal.Reason);
            StreamPromises.Reject(realm, promise, signal.Reason);
            return promise;
        }

        if (requestBody is { Source: null })
        {
            StreamPromises.Reject(realm, promise, realm.NewTypeError("Failed to fetch: Starling cannot upload a ReadableStream body."));
            return promise;
        }

        if (request.ParsedUrl.IsFile)
        {
            FetchFile(runtime, request, document, promise);
            return promise;
        }

        BlobUrlEntry? blobEntry = null;
        if (request.ParsedUrl.IsBlob && (blobEntry = FileApiBinding.ResolveSameOrigin(realm, request.ParsedUrl)) is null)
        {
            StreamPromises.Reject(realm, promise, realm.NewTypeError($"Failed to fetch: {request.Url} names no blob this page may read"));
            return promise;
        }

        var networkRequest = new NetworkRequest
        {
            Method = request.Method,
            Url = request.ParsedUrl,
            BlobUrlEntry = blobEntry,
            Headers = request.Headers.Clone(),
            Body = requestBody?.Source,
            Origin = EnvironmentOrigins.Of(realm, document),
            Referrer = request.ReferrerValue switch
            {
                RequestReferrer.Url url => url.Value,
                RequestReferrer.Client => UrlParser.Parse(WindowBinding.UrlFor(realm, document)) is { IsOk: true } documentUrl ? documentUrl.Value : null,
                _ => null,
            },
            ReferrerPolicy = request.ReferrerPolicy,
            Mode = request.Mode,
            Credentials = request.Credentials,
            Redirect = request.Redirect,
            Cache = request.Cache,
            Integrity = request.Integrity,
            UnsafeRequest = true,
            Metadata = RequestMetadata.ScriptApi(RequestDestination.Empty),
            Csp = EnvironmentPolicies.ForRequest(realm, document),
        };

        var cts = CancellationTokenSource.CreateLinkedTokenSource(WebSocketBinding.Lifetime(runtime));
        var settled = false;
        FetchBodies.NetworkBody? responseBody = null;
        var abortAlgorithm = signal.Add(reason =>
        {
            cts.Cancel();
            requestBody?.Cancel(reason);
            responseBody?.Abort(reason);
            if (!settled)
            {
                settled = true;
                StreamPromises.Reject(realm, promise, reason);
            }
        });

        var pending = TrackFetch(runtime);
        _ = Task.Run(async () =>
        {
            Result<NetworkResponse, FetchFailure> result;
            try
            {
                result = await client.FetchAsync(networkRequest, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                result = Result<NetworkResponse, FetchFailure>.Err(new FetchFailure(FetchFailureKind.Transport, "The fetch was aborted."));
            }

            realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
            {
                if (settled)
                {
                    if (result.IsOk)
                    {
                        _ = result.Value.DisposeAsync().AsTask();
                    }

                    return;
                }

                settled = true;
                if (result.IsErr)
                {
                    if (result.Error.Kind == FetchFailureKind.Blocked)
                    {
                        realm.ConsoleSink(ConsoleLevel.Error, $"Fetch API cannot load {request.Url}. {result.Error.Message}");
                    }

                    abortAlgorithm?.Remove();
                    StreamPromises.Reject(realm, promise, realm.NewTypeError("Failed to fetch"));
                    return;
                }

                var network = result.Value;
                network.Headers.Guard = HeadersGuard.Immutable;
                var response = new FetchResponse
                {
                    Type = network.Type,
                    Status = network.Status,
                    StatusText = network.StatusText,
                    Headers = network.Headers,
                    UrlList = network.UrlList,
                };
                if (network.Body is { } body)
                {
                    responseBody = FetchBodies.FromNetwork(runtime, network, body, () => abortAlgorithm?.Remove());
                    FetchBodies.Set(response, responseBody.Body);
                }
                else
                {
                    abortAlgorithm?.Remove();
                    _ = network.DisposeAsync().AsTask();
                }

                StreamPromises.Resolve(realm, promise, IdlInterfaces.Wrap(realm, response));
            }));
            pending.Dispose();
        }, CancellationToken.None);
        return promise;
    }

    /// <summary>Fetch §4.2 leaves file: URLs to the implementation. Only a page
    /// loaded from a file may read local files, and only with GET or HEAD.</summary>
    private static void FetchFile(JsRuntime runtime, FetchRequest request, Document document, JsPromise promise)
    {
        var realm = runtime.Realm;
        if (!WindowBinding.UrlFor(realm, document).StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            StreamPromises.Reject(realm, promise, realm.NewTypeError($"Failed to fetch: {request.Url} is a local file and the page is not"));
            return;
        }

        if (request.Method is not ("GET" or "HEAD"))
        {
            StreamPromises.Reject(realm, promise, realm.NewTypeError($"Failed to fetch: file URL only supports GET or HEAD ({request.Method})"));
            return;
        }

        if (EnvironmentPolicies.Of(realm, document).BlocksRequest(
            RequestMetadata.ScriptApi(RequestDestination.Empty), "", request.ParsedUrl, request.ParsedUrl, 0))
        {
            StreamPromises.Reject(realm, promise, realm.NewTypeError($"Failed to fetch: {CspList.BlockedMessage}"));
            return;
        }

        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri))
        {
            StreamPromises.Reject(realm, promise, realm.NewTypeError($"Failed to fetch: {request.Url} is not a valid file URL"));
            return;
        }

        var path = uri.LocalPath;
        var head = request.Method == "HEAD";
        var pending = TrackFetch(runtime);
        _ = Task.Run(async () =>
        {
            byte[]? bytes = null;
            string? error = null;
            if (!File.Exists(path))
            {
                error = $"File not found: {path}";
            }
            else
            {
                try
                {
                    bytes = head ? [] : await File.ReadAllBytesAsync(path).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    error = ex.Message;
                }
            }

            realm.Microtasks.Enqueue(() => runtime.WithActiveVm(() =>
            {
                if (bytes is null)
                {
                    StreamPromises.Reject(realm, promise, realm.NewTypeError($"Failed to fetch: {error}"));
                    return;
                }

                var response = FetchResponse.FromFile(request.ParsedUrl, path);
                FetchBodies.Set(response, head ? null : FetchBody.FromBytes(bytes));
                StreamPromises.Resolve(realm, promise, IdlInterfaces.Wrap(realm, response));
            }));
            pending.Dispose();
        }, CancellationToken.None);
    }

    /// <summary>"Extract" a body that is not a stream: its bytes and Content-Type, if any.</summary>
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

        string? type = IdlInterfaces.Unwrap<WebBlob>(body) is { } blob
            ? (blob.Type.Length > 0 ? blob.Type : null)
            : (body.IsObject && body.AsObject is JsArrayBuffer or JsTypedArray or JsDataView ? null : "text/plain;charset=UTF-8");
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
