using System.Runtime.CompilerServices;
using Starling.Bindings.Observers;
using Starling.Css.Cssom;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Dom.Events;
using Hosting = Starling.Js.Hosting;
using Starling.Js.Runtime;
using Starling.Net;
using Starling.Net.Http.Cookies;

namespace Starling.Bindings;

/// <summary>
/// Installs the browser global object and core Web API bindings on a
/// <see cref="JsRuntime"/>.
/// </summary>
/// <remarks>
/// <para><b>Window-as-global:</b> the realm's <see cref="JsRealm.GlobalObject"/>
/// is reused as the window object. Its <c>[[Prototype]]</c> is rewired to a
/// fresh <see cref="JsRealm.WindowPrototype"/> that inherits from
/// <see cref="JsRealm.EventTargetPrototype"/>, so an unqualified
/// <c>addEventListener('load', fn)</c> walks the chain to the EventTarget
/// implementation.</para>
/// <para><b>Footprints (simplifications):</b></para>
/// <list type="bullet">
///   <item><c>location</c> setters (assigning to <c>href</c> /
///   <c>location.href = ...</c>) mutate session history for same-document URLs.
///   Cross-document navigation is still reported to the console and ignored.</item>
///   <item>The host engine calls <see cref="FireDomContentLoaded"/> and
///   <see cref="FireLoad"/> when document loading completes.</item>
///   <item><c>innerWidth</c> / <c>innerHeight</c> default to 0 unless the host
///   supplies a viewport via <see cref="WindowInstallOptions"/>.</item>
/// </list>
/// </remarks>
public static class WindowBinding
{
    // realm → runtime: needed by EventTargetBinding to synthesize VMs when
    // host code dispatches events outside a JS-driven entry.
    private static readonly ConditionalWeakTable<JsRealm, JsRuntime> RealmToRuntime = new();
    // Cached Location object per Document — keeps identity stable.
    private static readonly ConditionalWeakTable<Document, JsObject> LocationCache = new();
    // Track the Window so we can fire load events on it later.
    private static readonly ConditionalWeakTable<JsRealm, Document> RealmToDocument = new();
    private static readonly ConditionalWeakTable<Document, JsRealm> ActiveRealms = new();
    private static readonly ConditionalWeakTable<Document, string> ParsedDocumentUrls = new();
    // realm → layout host (optional): supplied by the engine when a
    // pre-script layout snapshot is available. Bindings consult it for
    // getBoundingClientRect / offsetWidth / getComputedStyle.
    private static readonly ConditionalWeakTable<JsRealm, ILayoutHost> RealmToLayoutHost = new();

    // realm → animation host (optional): the Web Animations API backend that
    // element.animate() registers script animations with.
    private static readonly ConditionalWeakTable<JsRealm, IAnimationHost> RealmToAnimationHost = new();

    /// <summary>Install the full Window / EventTarget / Node / Element /
    /// Document surface on <paramref name="runtime"/>'s realm and bind it to
    /// <paramref name="document"/>. Idempotent per realm.</summary>
    public static Func<int, bool> Install(JsRuntime runtime, Document document, Js.Hosting.WindowState state, WindowInstallOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(document);
        var realm = runtime.Realm;
        RealmToRuntime.AddOrUpdate(realm, runtime);
        if (RealmToDocument.TryGetValue(realm, out var previous))
        {
            DeactivateDocument(previous);
        }

        RealmToDocument.AddOrUpdate(realm, document);
        ActiveRealms.AddOrUpdate(document, realm);
        var address = Hosting.DocumentAddress.Attach(document, state.History);
        HtmlActivation.SetHyperlinkHandler(document, (_, href) => NavigateLocation(realm, document, href, replace: false));
        var initialUrl = address.InitialUrl;
        if (options.LayoutHost is { } layoutHost)
        {
            RealmToLayoutHost.AddOrUpdate(realm, layoutHost);
        }

        if (options.AnimationHost is { } animationHost)
        {
            RealmToAnimationHost.AddOrUpdate(realm, animationHost);
        }

        // 1) EventTarget + Event + Node/Element/Document prototypes.
        EventTargetBinding.Install(realm);
        NodeBindings.Install(realm);
        DomExceptionBinding.Install(realm);
        CoreWebApiBinding.Install(runtime);
        CustomElementsBinding.Install(runtime, document);

        // 2) Window prototype: inherits from EventTarget so `addEventListener`
        //    resolves both as `window.addEventListener(...)` and unqualified.
        var windowProto = new JsObject(realm.EventTargetPrototype);
        realm.WindowPrototype = windowProto;

        var global = realm.GlobalObject;
        global.SetPrototypeOf(windowProto);
        // Bind the global to the same host EventTarget so listener bookkeeping
        // is per-realm.
        var hostWindowTarget = new InMemoryEventTarget();
        EventTargetBinding.BindWrapper(global, hostWindowTarget);
        // Mark this as the Window object so touch/wheel listeners on it pick up
        // the DOM default-passive value.
        EventTargetBinding.MarkWindowTarget(hostWindowTarget);
        document.WindowTarget = hostWindowTarget;

        // 3) Window-shaped own properties on the global.
        var docWrapper = DomWrappers.Wrap(realm, document);
        global.DefineOwnProperty("window",
            PropertyDescriptor.Data(JsValue.Object(global), writable: true, enumerable: true, configurable: true));
        global.DefineOwnProperty("self",
            PropertyDescriptor.Data(JsValue.Object(global), writable: true, enumerable: true, configurable: true));
        // Top-level browsing context with no parent/opener: parent, top, and
        // frames all refer to this window; opener is null (WHATWG HTML §window).
        // Without these, a script that climbs window.parent or reads
        // window.opener — e.g. testharness.js's _forEach_windows — walks off
        // into undefined and calls postMessage on a phantom window.
        global.DefineOwnProperty("parent",
            PropertyDescriptor.Data(JsValue.Object(global), writable: true, enumerable: true, configurable: true));
        global.DefineOwnProperty("top",
            PropertyDescriptor.Data(JsValue.Object(global), writable: true, enumerable: true, configurable: true));
        global.DefineOwnProperty("frames",
            PropertyDescriptor.Data(JsValue.Object(global), writable: true, enumerable: true, configurable: true));
        global.DefineOwnProperty("frameElement",
            PropertyDescriptor.Data(JsValue.Null, writable: false, enumerable: true, configurable: true));
        global.DefineOwnProperty("length",
            PropertyDescriptor.Data(JsValue.Number(0), writable: true, enumerable: true, configurable: true));
        global.DefineOwnProperty("opener",
            PropertyDescriptor.Data(JsValue.Null, writable: true, enumerable: true, configurable: true));
        global.DefineOwnProperty("document",
            PropertyDescriptor.Data(JsValue.Object(docWrapper), writable: true, enumerable: true, configurable: true));
        // `location` is exposed as an accessor on the global so reads always
        // resolve through LocationObjectFor (which caches per document). The
        // VM's LoadGlobal now routes through AbstractOperations.Get so the
        // getter is invoked correctly (was previously a data-property
        // workaround for the gap:opcode-fast-path-bypasses-accessors bug).
        // Cross-document navigation is outside this binding. Same-document
        // updates go through HistoryBinding and may dispatch hashchange.
        // Legacy `window.event` (HTML §window.event): the event currently being
        // dispatched, or undefined when no dispatch is active.
        EventTargetBinding.DefineAccessor(realm, global, "event",
            (_, _) => EventTargetBinding.GetCurrentEvent(realm));
        EventTargetBinding.DefineAccessor(realm, global, "location",
            (_, _) => JsValue.Object(LocationObjectFor(realm, document)),
            (_, args) =>
            {
                var target = args.Length > 0 ? IdlMarshal.ToDomString(realm, args[0]) : "";
                if (!NavigateLocation(realm, document, target, replace: false))
                {
                    realm.ConsoleSink(ConsoleLevel.Warn,
                        $"location assignment ignored (cross-document navigation not yet wired): {target}");
                }

                return JsValue.Undefined;
            });
        global.DefineOwnProperty("name",
            PropertyDescriptor.Data(JsValue.String(""), writable: true, enumerable: true, configurable: true));
        global.DefineOwnProperty("navigator",
            PropertyDescriptor.Data(JsValue.Object(BuildNavigator(realm, options.UserAgent)),
                writable: true, enumerable: true, configurable: true));
        var viewport = new Hosting.WindowViewport(options.InnerWidth, options.InnerHeight, () => LayoutHostForRealm(realm));
        global.DefineOwnProperty("innerWidth",
            PropertyDescriptor.Data(JsValue.Number(options.InnerWidth), writable: true, enumerable: true, configurable: true));
        global.DefineOwnProperty("innerHeight",
            PropertyDescriptor.Data(JsValue.Number(options.InnerHeight), writable: true, enumerable: true, configurable: true));
        global.DefineOwnProperty("devicePixelRatio",
            PropertyDescriptor.Data(JsValue.Number(options.DevicePixelRatio ?? 1), writable: true, enumerable: true, configurable: true));
        // CSSOM-View §4 window.screen. The headless/embedded "screen" is the
        // viewport: real pages only use it for sizing heuristics (React Native
        // Web's Dimensions reads screen.height at boot and throws when the
        // object is absent).
        global.DefineOwnProperty("screen",
            PropertyDescriptor.Data(JsValue.Object(BuildScreen(realm, viewport)),
                writable: true, enumerable: true, configurable: true));
        // CSSOM View §4 window.scrollX / scrollY: the viewport's scroll
        // offset, read live from the scroll store's root entry through the
        // layout host. No host → 0, matching
        // a never-scrolled document. pageXOffset/pageYOffset are the spec'd
        // aliases. Readonly attributes per WebIDL: getter only.
        WindowServicesBindings.InstallWindow(realm, global, viewport);
        WindowServicesBindings.InstallWindow(realm, global, address);
        // CSSOM View §4 window.scroll() / scrollTo() / scrollBy(): write the
        // root entry through the host (flush-if-dirty, clamp, store, flag —
        // no relayout). behavior:"smooth" is accepted and treated as instant.
        EventTargetBinding.DefineMethod(realm, global, "scroll",
            (_, args) => WindowScroll(realm, args, relative: false), length: 0);
        EventTargetBinding.DefineMethod(realm, global, "scrollTo",
            (_, args) => WindowScroll(realm, args, relative: false), length: 0);
        EventTargetBinding.DefineMethod(realm, global, "scrollBy",
            (_, args) => WindowScroll(realm, args, relative: true), length: 0);

        // HTML §8.1.4.6 reportError(e).
        EventTargetBinding.DefineMethod(realm, global, "reportError", (_, args) =>
        {
            if (args.Length == 0)
            {
                throw new JsThrow(realm.NewTypeError("reportError: 1 argument required, but only 0 present"));
            }

            EventTargetBinding.ReportException(realm, args[0], "Uncaught");
            return JsValue.Undefined;
        }, length: 1);

        // 4) Window-as-EventTarget convenience: `addEventListener` already
        //    resolves through the prototype chain. Nothing more to do —
        //    `window.addEventListener('load', fn)` and unqualified
        //    `addEventListener('load', fn)` go to the same EventTarget impl.

        // 5) B5-3: optional fetch + XHR install when an HTTP client is supplied.
        if (options.HttpClient is { } httpClient)
        {
            FetchBinding.Install(runtime, httpClient, document);
            XhrBinding.Install(runtime, httpClient, document);
        }

        // 6) B5-5: history, storage, cookies, performance. HistoryBinding
        //    installs first so WindowBinding.UrlFor consults its current entry
        //    when other bindings read the document URL during their own setup.
        var traverse = HistoryBinding.Install(runtime, state.History);
        StorageBinding.Install(runtime, state.LocalStorage.ForDocument(state.StorageUrl), state.SessionStorage.ForDocument(state.StorageUrl));
        CookieBinding.Install(runtime, document, options.CookieJar ?? options.HttpClient?.CookieJar);
        PerformanceBinding.Install(runtime,
            () => (DateTimeOffset.UtcNow - DateTimeOffset.UnixEpoch).TotalMilliseconds,
            options.MonotonicTimeMs);

        // 7) B5-4: MutationObserver / IntersectionObserver / ResizeObserver
        // surfaces. JS-side only — records are not yet produced (see each
        // binding's file-level TODO for the missing DOM/layout hook).
        MutationObserverBinding.Install(runtime, document);
        IntersectionObserverBinding.Install(runtime, document, options.LayoutHost, options.InnerWidth, options.InnerHeight);
        ResizeObserverBinding.Install(runtime, document);

        // 8) getComputedStyle(el, pseudoElt?) — consults the optional
        // ILayoutHost. Returns a CSSStyleDeclaration-shaped object backed
        // by host.GetComputedProperty; with no host installed, every
        // property reads as the empty string (matches an un-styled doc).
        InstallGetComputedStyle(realm, global);

        // 8b) matchMedia(query) — CSSOM View §4.2. Resolves `matches` once
        //     against the layout host's media context; with no host it is
        //     false. There is no resize signal behind the seam, so the list
        //     never changes and the listener methods are accepted but inert.
        InstallMatchMedia(realm, global, viewport);

        // 9) M3-31: Web Crypto minimal surface — crypto.getRandomValues +
        //    crypto.randomUUID. crypto.subtle is intentionally left undefined.
        CryptoBinding.Install(runtime);

        // 10) Interfaces that tools/Starling.IdlGen binds in full. Selection
        //     takes and returns Range objects, so the Range group comes first.
        RangeBindings.Install(realm);
        SelectionBindings.Install(realm);
        DomParsingBindings.Install(realm);
        CssomBindings.InstallWithStyleAttributes(realm);

        // 12) WPT-07: stash parent-realm env so iframes inside this realm
        //    can fetch their src through the same HTTP client + resolve
        //    relative URLs against the document URL.
        IFrameBinding.RegisterParent(realm, initialUrl, state, options.HttpClient);

        // 13) CSS-V1 JS-OM: window.CSS namespace (Typed OM numeric factories,
        //     CSS.escape, CSS.registerProperty) + CSSStyleValue.parse.
        CssBinding.Install(realm);

        // 14) CSS Font Loading 3: document.fonts (FontFaceSet) + FontFace ctor,
        //     seeded from the document's @font-face rules.
        FontFaceBinding.Install(realm, document);

        // 15) Small WebAssembly JS API spike backed by Wasmtime.NET.
        WebAssemblyBinding.Install(runtime);

        // 16) Members that Web IDL describes in full: constants, event handler
        //     attributes and reflected attributes. This runs last, because it
        //     adds members only to the interfaces that exist and never replaces
        //     a member that an installer above defined.
        Generated.DeclarativeMembersGenerated.Install(realm, null);
        EventHandlers.Attach(realm, document);
        return traverse;
    }

    /// <summary>Resolve the runtime that backs the given realm. Returns null
    /// if <see cref="Install"/> was never called.</summary>
    internal static JsRuntime? RuntimeForRealm(JsRealm realm)
        => RealmToRuntime.TryGetValue(realm, out var r) ? r : null;

    /// <summary>Resolve the optional layout host for the realm. Bindings
    /// that surface layout-readback APIs (rect, offsets, computed style)
    /// call this; a null result means no snapshot was supplied, and the
    /// binding should fall back to spec-permitted defaults.</summary>
    internal static ILayoutHost? LayoutHostForRealm(JsRealm realm)
        => RealmToLayoutHost.TryGetValue(realm, out var h) ? h : null;

    /// <summary>window.scroll()/scrollTo()/scrollBy() — shared element/window
    /// argument parsing lives in <see cref="NodeBindings.ParseScrollArgs"/>.</summary>
    private static JsValue WindowScroll(JsRealm realm, JsValue[] args, bool relative)
    {
        if (LayoutHostForRealm(realm) is not { } host)
        {
            return JsValue.Undefined;
        }

        var cur = host.GetRootScrollMetrics();
        NodeBindings.ParseScrollArgs(args, relative, cur.ScrollLeft, cur.ScrollTop, out var x, out var y);
        host.SetRootScrollOffset(x, y);
        return JsValue.Undefined;
    }

    /// <summary>Resolve the optional Web Animations host for the realm; null
    /// when no engine host was installed (the binding then exposes a no-op
    /// Animation control surface).</summary>
    internal static IAnimationHost? AnimationHostForRealm(JsRealm realm)
        => RealmToAnimationHost.TryGetValue(realm, out var h) ? h : null;

    /// <summary>Install <c>window.getComputedStyle(elt, pseudoElt)</c>
    /// (CSSOM §9). Each call returns a new read-only declaration that reads
    /// the layout host when a property is read.</summary>
    private static void InstallGetComputedStyle(JsRealm realm, JsObject global)
    {
        var fn = new JsNativeFunction(realm, "getComputedStyle", 1, (_, args) =>
        {
            var element = args.Length > 0 ? DomWrappers.UnwrapElement(args[0]) : null;
            if (element is null)
            {
                throw new JsThrow(realm.NewTypeError("getComputedStyle requires an Element argument"));
            }

            var pseudoElement = args.Length > 1 && !args[1].IsNullish ? IdlMarshal.ToDomString(realm, args[1]) : string.Empty;
            return JsValue.Object(CssomBinding.BuildDeclaration(realm, ComputedStyle(realm, element, pseudoElement)));
        }, isConstructor: false);
        global.DefineOwnProperty("getComputedStyle",
            PropertyDescriptor.Data(JsValue.Object(fn), writable: true, enumerable: false, configurable: true));
    }

    // CSSOM §9 getComputedStyle steps 3 and 4: a pseudoElt that starts with a
    // colon selects a pseudo-element; one Starling does not generate has no
    // declarations. The legacy one-colon form names the CSS 2 pseudo-elements only.
    private static ComputedStyleDeclaration ComputedStyle(JsRealm realm, Element element, string pseudoElement)
    {
        var host = LayoutHostForRealm(realm);
        if (!pseudoElement.StartsWith(':'))
        {
            return new ComputedStyleDeclaration(name => host?.GetComputedProperty(element, name) ?? string.Empty);
        }

        var name = pseudoElement.StartsWith("::", StringComparison.Ordinal) ? pseudoElement[2..] : pseudoElement[1..];
        var kind = PseudoElementHelpers.FromName(name);
        var legacy = kind is PseudoElement.Before or PseudoElement.After or PseudoElement.FirstLine or PseudoElement.FirstLetter;
        if (kind is not (PseudoElement.Before or PseudoElement.After or PseudoElement.Marker)
            || (!pseudoElement.StartsWith("::", StringComparison.Ordinal) && !legacy))
        {
            return ComputedStyleDeclaration.Empty();
        }

        var cssName = kind.ToCssName();
        return new ComputedStyleDeclaration(property => host?.GetComputedPseudoProperty(element, cssName, property) ?? string.Empty);
    }

    /// <summary>Install <c>window.matchMedia(query)</c> returning a
    /// MediaQueryList whose <c>matches</c> is resolved once against the layout
    /// host (false with no host). <c>media</c> echoes the query; listener
    /// registration methods are accepted but inert (no media-change source).</summary>
    private static void InstallMatchMedia(JsRealm realm, JsObject global, Hosting.WindowViewport viewport)
    {
        EventTargetBinding.DefineMethod(realm, global, "matchMedia", (_, args) =>
        {
            var query = args.Length > 0 && !args[0].IsNullish ? IdlMarshal.ToDomString(realm, args[0]) : "";
            var mql = new JsObject(realm.ObjectPrototype);
            WindowServicesBindings.InstallMediaQueryList(realm, mql, viewport.MatchMedia(query));
            mql.DefineOwnProperty("onchange",
                PropertyDescriptor.Data(JsValue.Null, writable: true, enumerable: true, configurable: true));
            foreach (var m in new[] { "addListener", "removeListener", "addEventListener", "removeEventListener" })
            {
                EventTargetBinding.DefineMethod(realm, mql, m, (_, _) => JsValue.Undefined, length: 1);
            }

            EventTargetBinding.DefineMethod(realm, mql, "dispatchEvent", (_, _) => JsValue.False, length: 1);
            return JsValue.Object(mql);
        }, length: 1);
    }

    /// <summary>Build (or return cached) Location object for a document. The
    /// object is identity-stable per document so
    /// <c>location === location</c> holds.</summary>
    internal static JsObject LocationObjectFor(JsRealm realm, Document doc)
    {
        if (LocationCache.TryGetValue(doc, out var existing))
        {
            return existing;
        }

        var loc = new JsObject(realm.ObjectPrototype);
        var location = new Hosting.WindowLocation(() => UrlFor(realm, doc), target => NavigateLocation(realm, doc, target, replace: false));
        EventTargetBinding.DefineAccessor(realm, loc, "href",
            (_, _) => JsValue.String(location.Href),
            (_, args) =>
            {
                var target = args.Length > 0 ? IdlMarshal.ToDomString(realm, args[0]) : "";
                if (!NavigateLocation(realm, doc, target, replace: false))
                {
                    realm.ConsoleSink(ConsoleLevel.Warn,
                        $"location.href assignment ignored (cross-document navigation not yet wired): {target}");
                }

                return JsValue.Undefined;
            });
        WindowServicesBindings.InstallLocation(realm, loc, location);
        EventTargetBinding.DefineAccessor(realm, loc, "hash", (_, _) => JsValue.String(location.Hash), (_, args) =>
        {
            // The setter distinguishes a missing argument from an explicit undefined fragment.
            location.Hash = args.Length == 0 ? "" : IdlMarshal.ToDomString(realm, args[0]);
            return JsValue.Undefined;
        });
        // Keep origin after hash in Location's observable own-key order.
        EventTargetBinding.DefineAccessor(realm, loc, "origin", (_, _) => JsValue.String(location.Origin));
        EventTargetBinding.DefineMethod(realm, loc, "toString",
            (_, _) => JsValue.String(location.Href), length: 0);
        EventTargetBinding.DefineMethod(realm, loc, "assign", (_, args) =>
        {
            var target = args.Length > 0 ? IdlMarshal.ToDomString(realm, args[0]) : "";
            if (!NavigateLocation(realm, doc, target, replace: false))
            {
                realm.ConsoleSink(ConsoleLevel.Warn, $"location.assign ignored (cross-document navigation not yet wired): {target}");
            }

            return JsValue.Undefined;
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, loc, "replace", (_, args) =>
        {
            var target = args.Length > 0 ? IdlMarshal.ToDomString(realm, args[0]) : "";
            if (!NavigateLocation(realm, doc, target, replace: true))
            {
                realm.ConsoleSink(ConsoleLevel.Warn, $"location.replace ignored (cross-document navigation not yet wired): {target}");
            }

            return JsValue.Undefined;
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, loc, "reload",
            (_, _) => { realm.ConsoleSink(ConsoleLevel.Warn, "location.reload ignored (navigation not yet wired)"); return JsValue.Undefined; },
            length: 0);
        LocationCache.Add(doc, loc);
        return loc;
    }

    /// <summary>Resolve the URL string assigned to a document on install.
    /// Defaults to <c>about:blank</c> when none was specified. When the realm
    /// has a session history installed, its current entry takes precedence so
    /// <c>history.pushState</c> is reflected in <c>location.href</c>.</summary>
    internal static string UrlFor(JsRealm realm, Document doc)
    {
        if (DocumentHasBrowsingContext(realm, doc) && Hosting.DocumentAddress.For(doc) is { } address)
        {
            return RealmToDocument.TryGetValue(realm, out var main) && ReferenceEquals(main, doc) ? address.CurrentUrl : address.InitialUrl;
        }
        if (ParsedDocumentUrls.TryGetValue(doc, out var parsedUrl))
        {
            return parsedUrl;
        }

        // createDocument / createHTMLDocument produce documents with no browsing
        // context — their URL is "about:blank".
        return "about:blank";
    }

    /// <summary>Gives a document made by DOMParser its URL. The document stays
    /// without a browsing context.</summary>
    internal static void SetParsedDocumentUrl(Document doc, string url) => ParsedDocumentUrls.AddOrUpdate(doc, url);

    /// <summary>HTML §7.2.2: the associated Document of the realm's Window.</summary>
    internal static Document AssociatedDocument(JsRealm realm) =>
        RealmToDocument.TryGetValue(realm, out var document)
            ? document
            : throw new InvalidOperationException("WindowBinding.Install has not run for this realm.");

    internal static bool IsAssociatedDocument(JsRealm realm, Document doc) =>
        RealmToDocument.TryGetValue(realm, out var document) && ReferenceEquals(document, doc);

    internal static JsRealm? ActiveRealm(JsRealm realm, Document doc) =>
        ActiveRealms.TryGetValue(doc, out var active) ? active : IFrameBinding.RealmForDocument(realm, doc);

    internal static void DeactivateDocument(Document doc) => ActiveRealms.Remove(doc);

    /// <summary>True when the document is the realm's own document or an iframe's
    /// content document — i.e. associated with a browsing context. A document
    /// made by createDocument/createHTMLDocument is not.</summary>
    internal static bool DocumentHasBrowsingContext(JsRealm realm, Document doc)
        => (RealmToDocument.TryGetValue(realm, out var main) && ReferenceEquals(main, doc))
            || IFrameBinding.WindowForDocument(realm, doc) is not null;

    private static bool NavigateLocation(JsRealm realm, Document doc, string target, bool replace)
    {
        if (Hosting.DocumentAddress.For(doc) is not { } address)
        {
            return false;
        }
        var oldUrl = UrlFor(realm, doc);
        var change = address.Navigate(oldUrl, target, replace);
        if (change == Hosting.LocationChange.FragmentChanged)
        {
            FireWindowEvent(realm, new HashChangeEvent("hashchange")
            {
                OldURL = oldUrl,
                NewURL = UrlFor(realm, doc),
            });
        }

        return change != Hosting.LocationChange.Rejected;
    }

    /// <summary>Get the document's base URL (without falling back to
    /// about:blank). Returns null when the document was installed without one;
    /// the fetch binding uses this for relative-URL resolution.</summary>
    public static string? UrlForDocumentOrNull(Document doc)
        => Hosting.DocumentAddress.For(doc)?.InitialUrl;

    /// <summary>CSSOM-View §4 Screen. Width/height mirror the viewport (the
    /// embedded engine has no physical screen); colorDepth/pixelDepth are the
    /// universal 24; orientation is a minimal ScreenOrientation-shaped object
    /// (landscape/portrait derived from the aspect ratio, listener methods are
    /// accepted and never fire).</summary>
    private static JsObject BuildScreen(JsRealm realm, Hosting.WindowViewport viewport)
    {
        var screen = new JsObject(realm.ObjectPrototype);
        void Num(string name, double v) => screen.DefineOwnProperty(name,
            PropertyDescriptor.Data(JsValue.Number(v), writable: false, enumerable: true, configurable: true));
        Num("width", viewport.Width);
        Num("height", viewport.Height);
        Num("availWidth", viewport.Width);
        Num("availHeight", viewport.Height);
        Num("availLeft", 0);
        Num("availTop", 0);
        Num("colorDepth", 24);
        Num("pixelDepth", 24);

        var orientation = new JsObject(realm.ObjectPrototype);
        orientation.DefineOwnProperty("type",
            PropertyDescriptor.Data(JsValue.String(viewport.Orientation),
                writable: false, enumerable: true, configurable: true));
        orientation.DefineOwnProperty("angle",
            PropertyDescriptor.Data(JsValue.Number(0), writable: false, enumerable: true, configurable: true));
        foreach (var m in new[] { "addEventListener", "removeEventListener" })
        {
            orientation.DefineOwnProperty(m, PropertyDescriptor.Data(
                JsValue.Object(new JsNativeFunction(realm, m, 2, (_, _) => JsValue.Undefined, isConstructor: false)),
                writable: true, enumerable: false, configurable: true));
        }

        screen.DefineOwnProperty("orientation",
            PropertyDescriptor.Data(JsValue.Object(orientation), writable: false, enumerable: true, configurable: true));
        return screen;
    }

    private static JsObject BuildNavigator(JsRealm realm, string? userAgent)
    {
        var nav = new JsObject(realm.ObjectPrototype);
        var navigator = new Hosting.WindowNavigator(userAgent);
        WindowServicesBindings.InstallNavigator(realm, nav, navigator);
        // The pinned IDL has no WebDriver fragment for the generator to read.
        EventTargetBinding.DefineAccessor(realm, nav, "webdriver", (_, _) => JsValue.Boolean(navigator.Webdriver));
        // navigator.sendBeacon — stub that returns false (no background send).
        EventTargetBinding.DefineMethod(realm, nav, "sendBeacon", (_, _) => JsValue.False, length: 2);
        return nav;
    }

    /// <summary>Dispatches <c>DOMContentLoaded</c> on the document and mirrors
    /// it to the window target for host-driven document loading.</summary>
    public static void FireDomContentLoaded(JsRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        if (!RealmToDocument.TryGetValue(runtime.Realm, out var doc))
        {
            return;
        }
        // Dispatch on the document so `document.addEventListener('DOMContentLoaded')`
        // fires (and bubbles through the DOM ancestor chain).
        doc.DispatchEvent(new Event("DOMContentLoaded", new EventInit(Bubbles: true, Cancelable: false)));

        // Per HTML, DOMContentLoaded's propagation path includes the Window, so
        // `window.addEventListener('DOMContentLoaded', …)` must also fire.
        // The Window is a separate host EventTarget that is not part of the DOM
        // node tree, so EventDispatcher's ParentNode walk never reaches it —
        // fire a sibling event on the window host target to cover it. Deferred-
        // bundle loaders very commonly register on window, not document.
        var windowTarget = EventTargetBinding.ResolveHost(JsValue.Object(runtime.Realm.GlobalObject));
        windowTarget?.DispatchEvent(new Event("DOMContentLoaded", new EventInit(Bubbles: false, Cancelable: false)));

        // HTML §iframe "process the iframe attributes": iframes that carry a src
        // straight from the parser never ran the attribute setter, so kick off
        // their subframe loads now. The fetch is asynchronous and settles through
        // the parent's microtask queue during the post-DOMContentLoaded pump, so
        // contentDocument is populated before the window 'load' event that tests
        // wait on. (Setting src from script still loads via OnSrcSet directly.)
        if (doc.DocumentElement is { } root)
        {
            foreach (var el in root.DescendantElements().ToList())
            {
                if (IFrameBinding.IsFrameElement(el) && !string.IsNullOrEmpty(el.GetAttribute("src")))
                {
                    IFrameBinding.LoadSubframeNow(runtime.Realm, el);
                }
            }
        }
    }

    /// <summary>Dispatches <c>load</c> on the window target after host-driven
    /// document loading completes, then <c>pageshow</c>.</summary>
    public static void FireLoad(JsRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        FireWindowEvent(runtime.Realm, new Event("load"));
        FirePageTransition(runtime.Realm, "pageshow");
    }

    public static void FireBeforeUnload(JsRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        FireWindowEvent(runtime.Realm, new BeforeUnloadEvent("beforeunload", new EventInit(Cancelable: true)));
    }

    /// <summary>Dispatches <c>pagehide</c>, then <c>unload</c>.</summary>
    public static void FireUnload(JsRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        FirePageTransition(runtime.Realm, "pagehide");
        FireWindowEvent(runtime.Realm, new Event("unload"));
    }

    // [HTML] "fire a page transition event". Starling keeps no back/forward
    // cache, so a page is never persisted.
    private static void FirePageTransition(JsRealm realm, string type) =>
        FireWindowEvent(realm, new PageTransitionEvent(type, new EventInit(Bubbles: true, Cancelable: true)) { Persisted = false });

    private static void FireWindowEvent(JsRealm realm, Event ev)
    {
        if (EventTargetBinding.ResolveHost(JsValue.Object(realm.GlobalObject)) is not { } hostTarget)
        {
            return;
        }

        ev.IsTrusted = true;
        hostTarget.DispatchEvent(ev);
    }

}

internal static partial class WindowServicesBindings
{
    private static readonly ConditionalWeakTable<JsObject, JsArray> Languages = [];

    private static partial JsValue NavigatorLanguages(JsRealm realm, Hosting.WindowNavigator self, JsObject wrapper) =>
        JsValue.Object(Languages.GetValue(wrapper, _ => new JsArray(realm, [JsValue.String(self.Language), JsValue.String("en")])));
}

/// <summary>Optional knobs for <see cref="WindowBinding.Install"/>.</summary>
public readonly record struct WindowInstallOptions(
    string? UserAgent = null,
    double InnerWidth = 0,
    double InnerHeight = 0,
    StarlingHttpClient? HttpClient = null,
    CookieJar? CookieJar = null,
    ILayoutHost? LayoutHost = null,
    IAnimationHost? AnimationHost = null,
    Func<double>? MonotonicTimeMs = null)
{
    /// <summary>Value of <c>window.devicePixelRatio</c>; null means 1.</summary>
    public double? DevicePixelRatio { get; init; }
}

internal static class ConditionalWeakTableExtensions
{
    public static void AddOrUpdate<TKey, TValue>(this ConditionalWeakTable<TKey, TValue> table, TKey key, TValue value)
        where TKey : class where TValue : class
    {
        if (table.TryGetValue(key, out _))
        {
            table.Remove(key);
        }

        table.Add(key, value);
    }
}
