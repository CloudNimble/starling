using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// Web Animations API §4 JS surface: <c>element.animate(keyframes, options)</c>
/// returning an <c>Animation</c> with an associated <c>KeyframeEffect</c>.
/// Keyframes + timing are translated into the neutral <see cref="IAnimationHost"/>
/// payloads and registered with the engine, which renders them through the same
/// compositor the declarative <c>@keyframes</c> path uses. With no host installed
/// the Animation object is still returned with inert (no-op) controls.
/// </summary>
internal static class WebAnimationsBinding
{
    // Per-realm registry of script-created Animation objects — backs
    // element.getAnimations() / document.getAnimations(). Entries live for the
    // realm's lifetime (canceled ones are filtered out on read); growth is
    // bounded by the page's animate() calls.
    private static readonly ConditionalWeakTable<JsRealm, ScriptAnimationSet> Registry = new();
    private static readonly ConditionalWeakTable<ScriptAnimation, JsObject> Wrappers = new();

    /// <summary>Binding-side state for one Animation object: playback handles
    /// plus the lazily created <c>finished</c> promise. The promise is only
    /// materialised on first <c>finished</c> access so a page that cancels an
    /// untouched animation never sees a spurious unhandled rejection.</summary>
    internal sealed class AnimationState(ScriptAnimation playback, JsRealm realm) : JsObject(realm.ObjectPrototype)
    {
        public ScriptAnimation Playback { get; } = playback;
        public JsValue FinishedPromise = JsValue.Undefined;
        public JsValue ResolveFinished = JsValue.Undefined;
        public JsValue RejectFinished = JsValue.Undefined;
        public bool PromiseSettled;
    }

    /// <summary>Implements <c>element.animate(keyframes, options)</c>.</summary>
    public static JsValue Animate(JsRealm realm, Element element, JsValue[] args)
    {
        var keyframes = ParseKeyframes(realm, args.Length > 0 ? args[0] : JsValue.Undefined);
        var timing = ParseTiming(args.Length > 1 ? args[1] : JsValue.Undefined);

        var host = WindowBinding.AnimationHostForRealm(realm);
        var playback = Registry.GetOrCreateValue(realm).Animate(host, element, keyframes, timing);
        var state = new AnimationState(playback, realm);
        BindAnimation(realm, state, keyframes, timing);
        Wrappers.Add(playback, state);
        // Surface engine-side completion/cancel on the JS object. The engine
        // invokes these from its tick (or an explicit Finish/Cancel); delivery
        // is deferred to a microtask so onfinish/oncancel and the finished
        // promise never run by synchronous re-entry.
        playback.Observe(() => QueueDelivery(realm, () => DeliverFinish(realm, state)),
            () => QueueDelivery(realm, () => DeliverCancel(realm, state)));
        return JsValue.Object(state);
    }

    /// <summary>Web Animations 1 §5.3/§6: the live (not canceled) script
    /// animations for <paramref name="element"/>, or for the whole document when
    /// <paramref name="element"/> is null. Declarative CSS animations are not
    /// surfaced here yet — only <c>element.animate()</c> ones.</summary>
    internal static JsValue GetAnimations(JsRealm realm, Element? element)
    {
        var items = new List<JsValue>();
        if (Registry.TryGetValue(realm, out var reg))
        {
            foreach (var animation in reg.GetAnimations(element))
            {
                if (Wrappers.TryGetValue(animation, out var wrapper))
                {
                    items.Add(JsValue.Object(wrapper));
                }
            }
        }
        return JsValue.Object(new JsArray(realm, items));
    }

    // ----- keyframe parsing --------------------------------------------------

    private static IReadOnlyList<AnimationKeyframeSpec> ParseKeyframes(JsRealm realm, JsValue value)
    {
        if (!value.IsObject)
        {
            return Array.Empty<AnimationKeyframeSpec>();
        }

        // Array form: [{opacity:0, offset:0}, {opacity:1}].
        if (JsArray.IsArray(value))
        {
            var arr = (JsArray)value.AsObject;
            var frames = new List<(double? Offset, List<KeyValuePair<string, string>> Decls)>(arr.Length);
            for (var i = 0; i < arr.Length; i++)
            {
                var item = arr[i];
                if (!item.IsObject)
                {
                    continue;
                }

                var obj = item.AsObject;
                double? offset = null;
                var off = obj.Get("offset");
                if (off.IsNumber)
                {
                    offset = off.AsNumber;
                }

                var decls = new List<KeyValuePair<string, string>>();
                foreach (var key in obj.EnumerableKeys())
                {
                    if (key is "offset" or "easing" or "composite")
                    {
                        continue;
                    }

                    decls.Add(new(CamelToKebab(key), CssText(realm, obj.Get(key))));
                }
                frames.Add((offset, decls));
            }
            return AnimationKeyframeSpec.FromFrames(frames);
        }

        // Property-indexed form: {opacity:[0,1], transform:['none','scale(2)']}.
        var src = value.AsObject;
        var props = new List<(string Name, List<string> Values)>();
        foreach (var key in src.EnumerableKeys())
        {
            if (key is "offset" or "easing" or "composite")
            {
                continue;
            }

            var v = src.Get(key);
            var values = new List<string>();
            if (JsArray.IsArray(v))
            {
                var a = (JsArray)v.AsObject;
                for (var i = 0; i < a.Length; i++)
                {
                    values.Add(CssText(realm, a[i]));
                }
            }
            else
            {
                values.Add(CssText(realm, v));
            }
            props.Add((CamelToKebab(key), values));
        }

        return AnimationKeyframeSpec.FromProperties(props);
    }

    // ----- timing parsing ----------------------------------------------------

    private static AnimationEffectTimingSpec ParseTiming(JsValue value)
    {
        double duration = 0, delay = 0, iterations = 1;
        string direction = "normal", fill = "none", easing = "linear";

        if (value.IsNumber)
        {
            duration = value.AsNumber;
        }
        else if (value.IsObject)
        {
            var o = value.AsObject;
            var dur = o.Get("duration");
            if (dur.IsNumber)
            {
                duration = dur.AsNumber;
            }

            var del = o.Get("delay");
            if (del.IsNumber)
            {
                delay = del.AsNumber;
            }

            var iter = o.Get("iterations");
            if (iter.IsNumber)
            {
                iterations = iter.AsNumber;
            }

            var dir = o.Get("direction"); if (!dir.IsNullish)
            {
                direction = JsValue.ToStringValue(dir);
            }

            var fl = o.Get("fill"); if (!fl.IsNullish)
            {
                fill = JsValue.ToStringValue(fl);
            }

            var ea = o.Get("easing"); if (!ea.IsNullish)
            {
                easing = JsValue.ToStringValue(ea);
            }
        }

        return new AnimationEffectTimingSpec(duration, delay, iterations, direction, fill, easing);
    }

    // ----- Animation / KeyframeEffect objects --------------------------------

    private static void BindAnimation(
        JsRealm realm, AnimationState anim,
        IReadOnlyList<AnimationKeyframeSpec> keyframes, AnimationEffectTimingSpec timing)
    {
        AnimationBindings.InstallAnimation(realm, anim, anim.Playback);
        anim.DefineOwnProperty("onfinish", PropertyDescriptor.Data(JsValue.Null, writable: true, enumerable: true, configurable: true));
        anim.DefineOwnProperty("oncancel", PropertyDescriptor.Data(JsValue.Null, writable: true, enumerable: true, configurable: true));

        anim.DefineOwnProperty("effect",
            PropertyDescriptor.Data(JsValue.Object(BuildKeyframeEffect(realm, keyframes, timing)),
                writable: true, enumerable: true, configurable: true));

        // EventTarget surface — still inert: finish/cancel are delivered via
        // the onfinish/oncancel handler properties; addEventListener-based
        // listeners are a follow-up.
        foreach (var m in new[] { "addEventListener", "removeEventListener" })
        {
            EventTargetBinding.DefineMethod(realm, anim, m, (_, _) => JsValue.Undefined, length: 2);
        }

    }

    // ----- finished promise + finish/cancel delivery --------------------------

    /// <summary>Lazily create the <c>finished</c> promise. If the animation has
    /// already finished or been canceled, the new promise settles immediately —
    /// settlement only schedules reaction jobs on the microtask queue, so no
    /// user code runs synchronously here.</summary>
    internal static JsValue GetFinishedPromise(JsRealm realm, AnimationState state)
    {
        if (!state.FinishedPromise.IsUndefined)
        {
            return state.FinishedPromise;
        }

        state.FinishedPromise = FetchBinding.MakePromise(realm, (resolve, reject) =>
        {
            state.ResolveFinished = resolve;
            state.RejectFinished = reject;
        });
        if (state.Playback.Canceled && !state.PromiseSettled)
        {
            state.PromiseSettled = true;
            AbstractOperations.Call(realm.ActiveVm, state.RejectFinished, JsValue.Undefined,
                new[] { FetchBinding.MakeAbortError(realm, JsValue.Undefined) });
        }
        else if (state.Playback.Finished && !state.PromiseSettled)
        {
            state.PromiseSettled = true;
            AbstractOperations.Call(realm.ActiveVm, state.ResolveFinished, JsValue.Undefined,
                new[] { JsValue.Object(state) });
        }
        return state.FinishedPromise;
    }

    /// <summary>Queue finish delivery on the realm's microtask queue. Safe to
    /// call from the engine tick thread — the queue is thread-safe and the JS
    /// work happens when the host drains it.</summary>
    private static void QueueDelivery(JsRealm realm, Action deliver)
    {
        var runtime = WindowBinding.RuntimeForRealm(realm);
        realm.Microtasks.Enqueue(() =>
        {
            if (runtime is null)
            {
                deliver();
            }
            else
            {
                runtime.WithActiveVm(deliver);
            }
        });
    }

    private static void DeliverFinish(JsRealm realm, AnimationState state)
    {
        state.Playback.MarkFinished();
        if (!state.PromiseSettled && !state.ResolveFinished.IsUndefined)
        {
            state.PromiseSettled = true;
            AbstractOperations.Call(realm.ActiveVm, state.ResolveFinished, JsValue.Undefined,
                new[] { JsValue.Object(state) });
        }
        var handler = state.Get("onfinish");
        if (AbstractOperations.IsCallable(handler))
        {
            AbstractOperations.Call(realm.ActiveVm, handler, JsValue.Object(state),
                new[] { BuildPlaybackEvent(realm, state, "finish") });
        }
    }

    private static void DeliverCancel(JsRealm realm, AnimationState state)
    {
        if (!state.Playback.TryMarkCanceled())
        {
            return;
        }

        if (!state.PromiseSettled && !state.RejectFinished.IsUndefined)
        {
            state.PromiseSettled = true;
            AbstractOperations.Call(realm.ActiveVm, state.RejectFinished, JsValue.Undefined,
                new[] { FetchBinding.MakeAbortError(realm, JsValue.Undefined) });
        }
        var handler = state.Get("oncancel");
        if (AbstractOperations.IsCallable(handler))
        {
            AbstractOperations.Call(realm.ActiveVm, handler, JsValue.Object(state),
                new[] { BuildPlaybackEvent(realm, state, "cancel") });
        }
    }

    /// <summary>Minimal AnimationPlaybackEvent-shaped payload for the
    /// onfinish/oncancel handlers.</summary>
    private static JsValue BuildPlaybackEvent(JsRealm realm, AnimationState state, string type)
    {
        var o = new JsObject(realm.ObjectPrototype);
        o.DefineOwnProperty("type", PropertyDescriptor.Data(JsValue.String(type), writable: true, enumerable: true, configurable: true));
        o.DefineOwnProperty("target", PropertyDescriptor.Data(JsValue.Object(state), writable: true, enumerable: true, configurable: true));
        o.DefineOwnProperty("currentTime", PropertyDescriptor.Data(
            JsValue.Number(state.Playback.CurrentTime), writable: true, enumerable: true, configurable: true));
        o.DefineOwnProperty("timelineTime", PropertyDescriptor.Data(
            JsValue.Number(state.Playback.StartTime), writable: true, enumerable: true, configurable: true));
        return JsValue.Object(o);
    }

    private static JsObject BuildKeyframeEffect(
        JsRealm realm, IReadOnlyList<AnimationKeyframeSpec> keyframes, AnimationEffectTimingSpec timing)
    {
        var effect = new JsObject(realm.ObjectPrototype);
        AnimationBindings.InstallKeyframeEffect(realm, effect, keyframes);
        AnimationBindings.InstallAnimationEffect(realm, effect, timing);
        return effect;
    }

    internal static JsObject BuildTiming(JsRealm realm, AnimationEffectTimingSpec t, bool computed)
    {
        var o = new JsObject(realm.ObjectPrototype);
        void Num(string k, double v) => o.DefineOwnProperty(k, PropertyDescriptor.Data(JsValue.Number(v), writable: true, enumerable: true, configurable: true));
        void Str(string k, string v) => o.DefineOwnProperty(k, PropertyDescriptor.Data(JsValue.String(v), writable: true, enumerable: true, configurable: true));
        Num("delay", t.DelayMs);
        Num("endDelay", 0);
        Num("duration", t.DurationMs);
        Num("iterations", t.Iterations);
        Num("iterationStart", 0);
        Str("direction", t.Direction);
        Str("fill", t.Fill);
        Str("easing", t.Easing);
        if (computed)
        {
            Num("activeDuration", t.ActiveDuration);
            Num("endTime", t.EndTime);
        }
        return o;
    }

    // ----- helpers -----------------------------------------------------------

    private static string CssText(JsRealm realm, JsValue v)
    {
        if (v.IsObject)
        {
            var ts = v.AsObject.Get("toString");
            if (AbstractOperations.IsCallable(ts))
            {
                return JsValue.ToStringValue(AbstractOperations.Call(realm.ActiveVm, ts, v, Array.Empty<JsValue>())).Trim();
            }
        }
        return JsValue.ToStringValue(v).Trim();
    }

    private static string CamelToKebab(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length + 4);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (char.IsUpper(c)) { if (i > 0) { sb.Append('-'); } sb.Append(char.ToLowerInvariant(c)); }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

}

internal static partial class AnimationBindings
{
    private static partial JsValue AnimationPlayState(JsRealm realm, ScriptAnimation self, JsObject wrapper) => JsValue.String(self.PlayState);
    private static partial JsValue AnimationStartTime(JsRealm realm, ScriptAnimation self, JsObject wrapper) => JsValue.Number(self.StartTime);
    private static partial JsValue GetAnimationCurrentTime(JsRealm realm, ScriptAnimation self, JsObject wrapper) => JsValue.Number(self.CurrentTime);
    private static partial void SetAnimationCurrentTime(JsRealm realm, ScriptAnimation self, JsObject wrapper, JsValue value)
    {
        if (value.IsNumber)
        {
            self.CurrentTime = value.AsNumber;
        }
    }

    private static partial JsValue AnimationFinished(JsRealm realm, ScriptAnimation self, JsObject wrapper) =>
        WebAnimationsBinding.GetFinishedPromise(realm, (WebAnimationsBinding.AnimationState)wrapper);

    private static partial JsValue AnimationReady(JsRealm realm, ScriptAnimation self, JsObject wrapper) =>
        FetchBinding.ResolvedPromise(realm, JsValue.Object(wrapper));

    private static partial JsValue AnimationEffectGetTiming(JsRealm realm, AnimationEffectTimingSpec self, JsObject wrapper) =>
        JsValue.Object(WebAnimationsBinding.BuildTiming(realm, self, computed: false));

    private static partial JsValue AnimationEffectGetComputedTiming(JsRealm realm, AnimationEffectTimingSpec self, JsObject wrapper) =>
        JsValue.Object(WebAnimationsBinding.BuildTiming(realm, self, computed: true));

    private static partial JsValue KeyframeEffectGetKeyframes(JsRealm realm, IReadOnlyList<AnimationKeyframeSpec> self, JsObject wrapper)
    {
        var items = new List<JsValue>(self.Count);
        foreach (var frame in self)
        {
            var obj = new JsObject(realm.ObjectPrototype);
            obj.DefineOwnProperty("offset", PropertyDescriptor.Data(JsValue.Number(frame.Offset), writable: true, enumerable: true, configurable: true));
            foreach (var (name, value) in frame.Declarations)
            {
                obj.DefineOwnProperty(NodeBindings.KebabToCamelPublic(name), PropertyDescriptor.Data(JsValue.String(value), writable: true, enumerable: true, configurable: true));
            }

            items.Add(JsValue.Object(obj));
        }

        return JsValue.Object(new JsArray(realm, items));
    }
}
