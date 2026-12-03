using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Js.Hosting;

namespace Starling.Bindings.Observers;

public static class IntersectionObserverBinding
{
    private static readonly ConditionalWeakTable<Document, List<WeakReference<IntersectionObserver>>> DocStates = new();

    // Per-runtime registry so the backend pump can drive delivery without holding
    // a reference to every observer the page constructs. Keyed weakly on the
    // runtime; the list keeps observers alive for as long as the page can still
    // reach (and fire) them, and carries the live layout host + viewport size.
    private static readonly ConditionalWeakTable<JsRuntime, ObserverRegistry> Registries = new();

    private sealed class ObserverRegistry
    {
        public ILayoutHost? LayoutHost;
        public double ViewportWidth;
        public double ViewportHeight;
        public readonly List<IntersectionObserver> Live = new();
    }

    internal static void Register(Document doc, IntersectionObserver state)
    {
        var list = DocStates.GetValue(doc, static _ => new List<WeakReference<IntersectionObserver>>());
        foreach (var w in list)
        {
            if (w.TryGetTarget(out var s) && ReferenceEquals(s, state))
            {
                return;
            }
        }

        list.Add(new WeakReference<IntersectionObserver>(state));
    }

    /// <summary>
    /// Runs the "update intersection observations" step for every observer in
    /// <paramref name="doc"/> against <paramref name="viewport"/> (the visible
    /// region in document CSS px — scroll offset as origin, viewport size as
    /// extent). Targets that crossed their threshold get a record delivered to
    /// the callback. Returns true when any record was delivered.
    /// </summary>
    public static bool UpdateForDocument(Document doc, LayoutRect viewport)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (!DocStates.TryGetValue(doc, out var list))
        {
            return false;
        }

        var any = false;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (!list[i].TryGetTarget(out var state))
            {
                list.RemoveAt(i);
                continue;
            }
            any |= Deliver(state, viewport, null);
        }
        return any;
    }

    public static void Install(JsRuntime runtime, Document document)
        => Install(runtime, document, layoutHost: null, viewportWidth: 0, viewportHeight: 0);

    public static void Install(JsRuntime runtime, Document document,
        ILayoutHost? layoutHost, double viewportWidth, double viewportHeight)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(document);
        var realm = runtime.Realm;

        // The registry tracks the live viewport/host even across a re-install
        // (e.g. a relayout rebuilds the layout host); refresh it every call.
        var registry = Registries.GetOrCreateValue(runtime);
        registry.LayoutHost = layoutHost;
        registry.ViewportWidth = viewportWidth;
        registry.ViewportHeight = viewportHeight;

        if (realm.IntersectionObserverConstructor is not null)
        {
            return;
        }
        IntersectionObservationBindings.Install(realm);
        realm.IntersectionObserverConstructor = realm.GlobalObject.Get("IntersectionObserver").AsObject;
        realm.IntersectionObserverPrototype = IdlInterfaces.ExistingPrototype(realm, "IntersectionObserver");
        realm.IntersectionObserverEntryPrototype = new JsObject(realm.ObjectPrototype);
    }

    /// <summary>True when at least one observed target has an undelivered
    /// intersection notification (an initial report, or a threshold-bucket
    /// change since the last delivery). The backend polls this to decide
    /// whether the page has settled.</summary>
    public static bool HasPending(JsRuntime runtime)
    {
        if (!Registries.TryGetValue(runtime, out var reg))
        {
            return false;
        }

        foreach (var obs in reg.Live)
        {
            if (obs.HasPending(new(0, 0, reg.ViewportWidth, reg.ViewportHeight), reg.LayoutHost ?? WindowBinding.LayoutHostForRealm(runtime.Realm)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Run the "update intersection observations" step for every live
    /// observer against the realm's current (unscrolled) viewport and invoke the
    /// callbacks that have queued entries. Returns true when any callback was
    /// invoked (so the backend keeps pumping). Safe to call when nothing is
    /// pending — it no-ops and returns false.</summary>
    public static bool RunPending(JsRuntime runtime)
    {
        if (!Registries.TryGetValue(runtime, out var reg))
        {
            return false;
        }

        var delivered = false;
        // Snapshot the list: a callback may construct/destroy observers.
        foreach (var obs in reg.Live.ToArray())
        {
            delivered |= Deliver(obs, new(0, 0, reg.ViewportWidth, reg.ViewportHeight), reg.LayoutHost);
        }

        return delivered;
    }

    private static (Element? root, string rootMargin, IReadOnlyList<double> thresholds) ParseOptions(JsRealm realm, JsValue raw)
    {
        Element? root = null;
        var rootMargin = "0px 0px 0px 0px";
        IReadOnlyList<double> thresholds = new[] { 0.0 };

        if (raw.IsUndefined || raw.IsNull)
        {
            return (root, rootMargin, thresholds);
        }

        if (!raw.IsObject)
        {
            throw new JsThrow(realm.NewTypeError("IntersectionObserver: options must be an object"));
        }

        var o = raw.AsObject;

        var rootV = o.Get("root");
        if (!rootV.IsUndefined && !rootV.IsNull)
        {
            if (DomWrappers.UnwrapElement(rootV) is { } el)
            {
                root = el;
            }
            // Document roots are spec-allowed too; we silently ignore non-Element roots for now.
        }

        var rm = o.Get("rootMargin");
        if (!rm.IsUndefined && !rm.IsNull)
        {
            rootMargin = JsValue.ToStringValue(rm);
        }

        var th = o.Get("threshold");
        if (!th.IsUndefined && !th.IsNull)
        {
            if (th.IsObject && th.AsObject is JsArray arr)
            {
                var list = new List<double>(arr.Length);
                for (var i = 0; i < arr.Length; i++)
                {
                    var n = JsValue.ToNumber(arr[i]);
                    if (double.IsNaN(n) || n < 0 || n > 1)
                    {
                        throw new JsThrow(realm.NewRangeError("IntersectionObserver: threshold values must be in [0, 1]"));
                    }

                    list.Add(n);
                }
                thresholds = list;
            }
            else
            {
                var n = JsValue.ToNumber(th);
                if (double.IsNaN(n) || n < 0 || n > 1)
                {
                    throw new JsThrow(realm.NewRangeError("IntersectionObserver: threshold values must be in [0, 1]"));
                }

                thresholds = new[] { n };
            }
        }

        return (root, rootMargin, thresholds);
    }

    private sealed record Callback(JsRealm Realm, JsValue Function);
    private static readonly ConditionalWeakTable<IntersectionObserver, Callback> Callbacks = new();

    internal static IntersectionObserver Create(JsRealm realm, JsValue[] args)
    {
        var callback = ObserverCallback.Require(realm, args, "IntersectionObserver");
        var (root, margin, thresholds) = ParseOptions(realm, IdlMarshal.Argument(args, 1));
        var observer = new IntersectionObserver(root, margin, thresholds);
        Callbacks.Add(observer, new(realm, callback));
        Registries.GetOrCreateValue(realm.OwnerRuntime!).Live.Add(observer);
        return observer;
    }

    private static bool Deliver(IntersectionObserver observer, LayoutRect viewport, ILayoutHost? host)
    {
        var callback = Callbacks.GetValue(observer, static _ => throw new InvalidOperationException());
        var realm = callback.Realm;
        var entries = observer.Gather(viewport, host ?? WindowBinding.LayoutHostForRealm(realm));
        if (entries.Count == 0)
        {
            return false;
        }
        var batch = new JsValue[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            batch[i] = JsValue.Object(BuildEntry(realm, e.Target, e.Intersecting, e.Ratio, e.Bounds, e.Intersection, e.RootBounds));
        }
        ObserverCallback.Deliver(realm, callback.Function, observer, JsValue.Object(new JsArray(realm, batch)), "IntersectionObserver");
        return true;
    }
    private static JsObject BuildEntry(JsRealm realm, Element target, bool intersecting, double ratio,
        LayoutRect bounds, LayoutRect inter, LayoutRect root)
    {
        var entry = new JsObject(realm.IntersectionObserverEntryPrototype ?? realm.ObjectPrototype);
        Data(entry, "target", JsValue.Object(DomWrappers.Wrap(realm, target)));
        Data(entry, "isIntersecting", JsValue.Boolean(intersecting));
        Data(entry, "intersectionRatio", JsValue.Number(ratio));
        Data(entry, "boundingClientRect", JsValue.Object(BuildRect(realm, bounds)));
        Data(entry, "intersectionRect", JsValue.Object(BuildRect(realm, inter)));
        Data(entry, "rootBounds", JsValue.Object(BuildRect(realm, root)));
        Data(entry, "time", JsValue.Number(0));
        return entry;
    }

    private static JsObject BuildRect(JsRealm realm, LayoutRect r)
    {
        var o = new JsObject(realm.ObjectPrototype);
        Data(o, "x", JsValue.Number(r.X));
        Data(o, "y", JsValue.Number(r.Y));
        Data(o, "width", JsValue.Number(r.Width));
        Data(o, "height", JsValue.Number(r.Height));
        Data(o, "top", JsValue.Number(r.Top));
        Data(o, "right", JsValue.Number(r.Right));
        Data(o, "bottom", JsValue.Number(r.Bottom));
        Data(o, "left", JsValue.Number(r.Left));
        return o;
    }

    private static void Data(JsObject o, string name, JsValue value)
        => o.DefineOwnProperty(name,
            PropertyDescriptor.Data(value, writable: false, enumerable: true, configurable: false));
}
