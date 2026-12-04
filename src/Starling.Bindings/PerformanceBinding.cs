using System.Diagnostics;
using System.Runtime.CompilerServices;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// B5-5 — High Resolution Time Level 3 (W3C). Installs <c>performance</c> on
/// the window with <c>now()</c>, <c>timeOrigin</c>, the Performance Timeline 2
/// and User Timing 3 members (<c>mark</c>/<c>measure</c>/<c>getEntries*</c>/<c>clear*</c>),
/// and the legacy Navigation Timing Level 1 objects (<c>timing</c>/<c>navigation</c>).
/// </summary>
/// <remarks>
/// <para><b>Monotonicity:</b> <c>now()</c> is backed by
/// <see cref="Stopwatch.GetTimestamp"/>, which is guaranteed monotonic on
/// every supported platform (osx/linux/win). <c>timeOrigin</c> captures the
/// wall-clock time at install (UTC ms since epoch), so
/// <c>timeOrigin + now()</c> approximates wall-clock without ever going
/// backwards across an NTP adjustment.</para>
/// <para><b>Entry types:</b> only <c>mark</c> and <c>measure</c> are
/// produced. Resource, paint and navigation entries are absent, so
/// <c>PerformanceObserver.supportedEntryTypes</c> omits them.</para>
/// </remarks>
public static class PerformanceBinding
{
    // Legacy Navigation Timing Level 1 fields (performance.timing). Analytics
    // scripts read domInteractive/domComplete/loadEventEnd to compute page-load
    // metrics. Build-once table — avoids re-allocating per install.
    private static readonly string[] TimingFields =
    [
        "navigationStart", "unloadEventStart", "unloadEventEnd", "redirectStart", "redirectEnd",
        "fetchStart", "domainLookupStart", "domainLookupEnd", "connectStart", "connectEnd",
        "secureConnectionStart", "requestStart", "responseStart", "responseEnd",
        "domLoading", "domInteractive", "domContentLoadedEventStart", "domContentLoadedEventEnd",
        "domComplete", "loadEventStart", "loadEventEnd",
    ];

    private static readonly ConditionalWeakTable<JsRealm, StrongBox<Action<Action>>> TaskQueues = new();

    /// <summary>Routes performance observer tasks (Performance Timeline 2 §5.3)
    /// to <paramref name="queueTask"/>, such as the realm's event loop.</summary>
    internal static void UseTaskQueue(JsRealm realm, Action<Action> queueTask) =>
        TaskQueues.AddOrUpdate(realm, new StrongBox<Action<Action>>(queueTask));

    private static string? OptionalString(JsRealm realm, JsValue[] args, int index) =>
        IdlMarshal.Argument(args, index) is { IsUndefined: false } value ? IdlMarshal.ToDomString(realm, value) : null;

    public static void Install(JsRuntime runtime)
        => Install(runtime, () => (DateTimeOffset.UtcNow - DateTimeOffset.UnixEpoch).TotalMilliseconds, monotonicNowMs: null);

    /// <summary>Test seam: lets a suite pin <c>timeOrigin</c> deterministically.</summary>
    public static void Install(JsRuntime runtime, Func<double> wallClockMs)
        => Install(runtime, wallClockMs, monotonicNowMs: null);

    /// <summary>
    /// Install with an explicit monotonic clock backing <c>performance.now()</c>.
    /// The engine passes the simulated event-loop clock here so <c>now()</c> shares
    /// a timeline with <c>requestAnimationFrame</c> timestamps and <c>setTimeout</c>
    /// — otherwise a wall-clock <c>now()</c> and a simulated rAF timestamp disagree,
    /// and the common <c>(t - performance.now()) / duration</c> animation easing goes
    /// haywire (negative progress, never settling). When <paramref name="monotonicNowMs"/>
    /// is null, <c>now()</c> falls back to a real <see cref="Stopwatch"/>.
    /// </summary>
    public static void Install(JsRuntime runtime, Func<double> wallClockMs, Func<double>? monotonicNowMs)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(wallClockMs);

        var realm = runtime.Realm;
        if (realm.GlobalObject.HasOwn("performance"))
        {
            return;
        }

        var clock = new WindowPerformance(wallClockMs(), monotonicNowMs);

        var performance = new JsObject(realm.ObjectPrototype);
        WindowServicesBindings.InstallPerformance(realm, performance, clock);
        EventTargetBinding.DefineMethod(realm, performance, "toJSON",
            (_, _) =>
            {
                var json = new JsObject(realm.ObjectPrototype);
                json.DefineOwnProperty("timeOrigin",
                    PropertyDescriptor.Data(JsValue.Number(clock.TimeOrigin), writable: true, enumerable: true, configurable: true));
                return JsValue.Object(json);
            }, length: 0);

        // Performance Timeline 2 / User Timing 3. Observer tasks go to the event
        // loop that TimersBinding registers; before that, to the microtask queue.
        var timeline = new PerformanceTimeline(clock, task =>
        {
            if (TaskQueues.TryGetValue(realm, out var queue))
            {
                queue.Value!(task);
            }
            else
            {
                realm.Microtasks.Enqueue(task);
            }
        });
        PerformanceTimelineBindings.Install(realm, timeline);
        EventTargetBinding.DefineMethod(realm, performance, "mark",
            (_, args) => IdlInterfaces.Wrap(realm, PerformanceTimelineBindings.Mark(realm, args, queue: true)), length: 1);
        EventTargetBinding.DefineMethod(realm, performance, "measure",
            (_, args) => IdlInterfaces.Wrap(realm, PerformanceTimelineBindings.Measure(realm, args)), length: 1);
        EventTargetBinding.DefineMethod(realm, performance, "clearMarks", (_, args) =>
        {
            timeline.ClearMarks(OptionalString(realm, args, 0));
            return JsValue.Undefined;
        }, length: 0);
        EventTargetBinding.DefineMethod(realm, performance, "clearMeasures", (_, args) =>
        {
            timeline.ClearMeasures(OptionalString(realm, args, 0));
            return JsValue.Undefined;
        }, length: 0);
        EventTargetBinding.DefineMethod(realm, performance, "getEntries",
            (_, _) => PerformanceTimelineBindings.Entries(realm, timeline.GetEntries()), length: 0);
        EventTargetBinding.DefineMethod(realm, performance, "getEntriesByType", (_, args) =>
        {
            IdlMarshal.RequireArguments(realm, args, 1, "Performance", "getEntriesByType");
            return PerformanceTimelineBindings.Entries(realm, timeline.GetEntriesByType(IdlMarshal.ToDomString(realm, args[0])));
        }, length: 1);
        EventTargetBinding.DefineMethod(realm, performance, "getEntriesByName", (_, args) =>
        {
            IdlMarshal.RequireArguments(realm, args, 1, "Performance", "getEntriesByName");
            return PerformanceTimelineBindings.Entries(realm,
                timeline.GetEntriesByName(IdlMarshal.ToDomString(realm, args[0]), OptionalString(realm, args, 1)));
        }, length: 1);
        // Resource Timing is not produced; these keep feature-detected calls working.
        EventTargetBinding.DefineMethod(realm, performance, "clearResourceTimings", static (_, _) => JsValue.Undefined, length: 0);
        EventTargetBinding.DefineMethod(realm, performance, "setResourceTimingBufferSize", static (_, _) => JsValue.Undefined, length: 1);

        // Legacy Navigation Timing Level 1 — performance.timing. We have no real
        // navigation milestones, so every field reads the install time (origin,
        // integral ms): non-zero and self-consistent, which is all these
        // analytics scripts need to avoid dividing by zero.
        var startMs = JsValue.Number((long)clock.TimeOrigin);
        var timing = new JsObject(realm.ObjectPrototype);
        foreach (var field in TimingFields)
        {
            timing.DefineOwnProperty(field,
                PropertyDescriptor.Data(startMs, writable: false, enumerable: true, configurable: true));
        }
        performance.DefineOwnProperty("timing",
            PropertyDescriptor.Data(JsValue.Object(timing), writable: true, enumerable: true, configurable: true));

        // performance.navigation (legacy) — type 0 = navigate, 0 redirects.
        var navigation = new JsObject(realm.ObjectPrototype);
        navigation.DefineOwnProperty("type",
            PropertyDescriptor.Data(JsValue.Number(0), writable: false, enumerable: true, configurable: true));
        navigation.DefineOwnProperty("redirectCount",
            PropertyDescriptor.Data(JsValue.Number(0), writable: false, enumerable: true, configurable: true));
        performance.DefineOwnProperty("navigation",
            PropertyDescriptor.Data(JsValue.Object(navigation), writable: true, enumerable: true, configurable: true));

        realm.GlobalObject.DefineOwnProperty("performance",
            PropertyDescriptor.Data(JsValue.Object(performance), writable: true, enumerable: true, configurable: true));
    }
}
