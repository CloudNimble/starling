// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// The Web Animations API in a script session: the interfaces, the timing
/// model driven by the event loop's frames, promises, playback events and
/// the Web IDL conversions and errors. Frames advance the loop by the
/// difference between successive <c>PumpFrame</c> times.
/// </summary>
[TestClass]
[Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/", section: "6")]
public sealed class WebAnimationsBindingTests
{
    private const string Setup = """
        var el = document.createElement('div');
        document.body.appendChild(el);
        function fade(options) {
            return el.animate([{ opacity: 0 }, { opacity: 1 }], options === undefined ? 1000 : options);
        }
        function errorName(fn) {
            try { fn(); return 'none'; } catch (e) { return e.name; }
        }
        """;

    private static SessionPage NewPage()
    {
        var page = new SessionPage();
        page.Run(Setup);
        return page;
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#the-animation-interface", section: "6.4")]
    [SpecFact]
    public void Interfaces_have_the_IDL_prototype_chains_and_tags()
    {
        using var page = NewPage();

        page.Run("""
            log(Object.getPrototypeOf(Animation.prototype) === EventTarget.prototype);
            log(Object.getPrototypeOf(KeyframeEffect.prototype) === AnimationEffect.prototype);
            log(Object.getPrototypeOf(DocumentTimeline.prototype) === AnimationTimeline.prototype);
            log(Object.getPrototypeOf(CSSAnimation.prototype) === Animation.prototype);
            log(Object.getPrototypeOf(CSSTransition.prototype) === Animation.prototype);
            log(Object.prototype.toString.call(fade()));
            log(document.timeline instanceof DocumentTimeline);
            log(document.timeline === document.timeline);
            """);

        page.Log.Should().Equal("true", "true", "true", "true", "true", "[object Animation]", "true", "true");
    }

    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-interfaces", section: "3.7")]
    [SpecFact]
    public void Abstract_interfaces_and_calls_without_new_throw_TypeError()
    {
        using var page = NewPage();

        page.Run("""
            log(errorName(() => new AnimationEffect()));
            log(errorName(() => new AnimationTimeline()));
            log(errorName(() => new CSSAnimation()));
            log(errorName(() => Animation()));
            log(errorName(() => new KeyframeEffect({})));
            """);

        page.Log.Should().Equal("TypeError", "TypeError", "TypeError", "TypeError", "TypeError");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#playing-an-animation-section", section: "4.4.8")]
    [SpecFact]
    public void Animate_starts_pending_and_starts_on_the_next_frame_at_the_frame_time()
    {
        using var page = NewPage();
        page.Run("""
            var a = fade();
            log(a instanceof Animation);
            log(a.pending + ',' + a.playState + ',' + a.startTime + ',' + a.currentTime);
            requestAnimationFrame(t => log(t === document.timeline.currentTime && a.startTime === t));
            """);

        page.Session.PumpFrame(100);
        page.Session.PumpFrame(350);
        page.Run("log(a.pending + ',' + a.currentTime + ',' + a.effect.getComputedTiming().progress)");

        page.Log.Should().Equal("true", "true,running,null,0", "true", "false,250,0.25");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#the-documenttimeline-interface", section: "6.2")]
    [SpecFact]
    public void A_DocumentTimeline_with_an_origin_time_is_offset_from_the_document_timeline()
    {
        using var page = NewPage();
        page.Session.PumpFrame(500);

        page.Run("""
            var timeline = new DocumentTimeline({ originTime: 200 });
            log(timeline.currentTime + ',' + document.timeline.currentTime + ',' + timeline.duration);
            log(errorName(() => new DocumentTimeline({ originTime: NaN })));
            """);

        page.Log.Should().Equal("300,500,null", "TypeError");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#updating-the-finished-state", section: "4.4.14")]
    [SpecFact]
    public void Finishing_resolves_finished_then_fires_a_finish_AnimationPlaybackEvent()
    {
        using var page = NewPage();
        page.Run("""
            var a = fade(200);
            a.finished.then(value => log('promise:' + (value === a)));
            a.onfinish = e => log('onfinish:' + (e instanceof AnimationPlaybackEvent) + ':' + e.currentTime + ':' + (e.target === a));
            a.addEventListener('finish', e => log('listener:' + e.type));
            """);

        page.Session.PumpFrame(100);
        page.Session.PumpFrame(250);
        page.Log.Should().BeEmpty();
        page.Session.PumpFrame(400);

        page.Log.Should().Equal("promise:true", "onfinish:true:200:true", "listener:finish");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#canceling-an-animation-section", section: "4.4.11")]
    [SpecFact]
    public void Cancel_rejects_finished_with_AbortError_and_fires_cancel()
    {
        using var page = NewPage();
        page.Run("""
            var a = fade();
            var first = a.finished;
            first.catch(e => log('rejected:' + e.name + ':' + (e instanceof DOMException)));
            a.oncancel = e => log('cancel:' + e.currentTime + ':' + e.timelineTime);
            """);
        page.Session.PumpFrame(100);

        page.Run("a.cancel(); log(a.playState + ',' + (a.finished !== first) + ',' + a.currentTime)");
        page.Session.PumpFrame(200);

        page.Log.Should().Equal("idle,true,null", "rejected:AbortError:true", "cancel:null:100");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#the-current-ready-promise", section: "4.4.13")]
    [SpecFact]
    public void Ready_is_replaced_by_play_and_resolves_when_the_play_task_runs()
    {
        using var page = NewPage();
        page.Run("""
            var a = new Animation(new KeyframeEffect(el, { opacity: [0, 1] }, 1000));
            var initial = a.ready;
            a.play();
            log(a.ready !== initial);
            a.ready.then(r => log('ready:' + (r === a) + ':' + a.pending));
            """);

        page.Session.PumpFrame(50);

        page.Log.Should().Equal("true", "ready:true:false");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#finishing-an-animation-section", section: "4.4.15")]
    [SpecFact]
    public void Invalid_control_calls_throw_the_spec_errors()
    {
        using var page = NewPage();

        page.Run("""
            var a = fade();
            log(errorName(() => { a.playbackRate = 0; a.finish(); }));
            a.playbackRate = 1;
            var infinite = fade({ duration: 100, iterations: Infinity });
            log(errorName(() => infinite.finish()));
            log(errorName(() => { a.currentTime = null; }));
            var detached = new Animation(new KeyframeEffect(el, null, 100), null);
            log(errorName(() => detached.reverse()));
            log(errorName(() => { infinite.playbackRate = -1; infinite.cancel(); infinite.play(); }));
            """);

        page.Log.Should().Equal("InvalidStateError", "InvalidStateError", "TypeError", "InvalidStateError", "InvalidStateError");
    }

    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-double", section: "3.2.15")]
    [SpecFact]
    public void Nonfinite_playback_rate_is_rejected_without_changing_the_rate()
    {
        using var page = NewPage();

        page.Run("""
            var a = fade();
            a.playbackRate = 2;
            log(errorName(() => { a.playbackRate = NaN; }));
            log(errorName(() => a.updatePlaybackRate(Infinity)));
            log(a.playbackRate);
            """);

        page.Log.Should().Equal("TypeError", "TypeError", "2");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#seamlessly-updating-the-playback-rate-of-an-animation", section: "4.4.16")]
    [SpecFact]
    public void UpdatePlaybackRate_and_reverse_keep_the_current_time()
    {
        using var page = NewPage();
        page.Run("var a = fade();");
        page.Session.PumpFrame(100);
        page.Session.PumpFrame(500);

        page.Run("a.updatePlaybackRate(2); log(a.currentTime + ',' + a.playbackRate)");
        page.Session.PumpFrame(600);
        page.Session.PumpFrame(700);
        page.Run("log(a.currentTime + ',' + a.playbackRate); a.reverse();");
        page.Session.PumpFrame(800);
        page.Session.PumpFrame(900);
        page.Run("log(a.currentTime + ',' + a.playbackRate)");

        page.Log.Should().Equal("400,1", "700,2", "700,-2");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#dom-animationeffect-updatetiming", section: "6.5")]
    [SpecFact]
    public void Timing_reads_back_and_invalid_updates_throw_TypeError()
    {
        using var page = NewPage();

        page.Run("""
            var effect = new KeyframeEffect(el, { opacity: [0, 1] }, { duration: 1000, delay: 100, easing: 'ease-in', iterations: 2, fill: 'both' });
            var t = effect.getTiming();
            log([t.delay, t.duration, t.easing, t.iterations, t.fill, t.direction, t.endDelay, t.iterationStart].join(','));
            var c = effect.getComputedTiming();
            log([c.activeDuration, c.endTime, c.localTime, c.progress, c.currentIteration].join(','));
            log(new KeyframeEffect(el, null).getTiming().duration + ',' + new KeyframeEffect(el, null).getComputedTiming().duration);
            log(errorName(() => effect.updateTiming({ duration: -1 })));
            log(errorName(() => effect.updateTiming({ iterations: NaN })));
            log(errorName(() => effect.updateTiming({ easing: 'bogus' })));
            log(errorName(() => effect.updateTiming({ duration: 'fast' })));
            log(errorName(() => effect.updateTiming({ fill: 'sometimes' })));
            log(errorName(() => effect.updateTiming({ delay: Infinity })));
            effect.updateTiming({ duration: 'auto', direction: 'alternate' });
            t = effect.getTiming();
            log(t.duration + ',' + t.direction + ',' + t.delay);
            """);

        page.Log.Should().Equal(
            "100,1000,ease-in,2,both,normal,0,0",
            "2000,2100,,,",
            "auto,0",
            "TypeError", "TypeError", "TypeError", "TypeError", "TypeError", "TypeError",
            "auto,alternate,100");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#processing-a-keyframes-argument", section: "6.6.4")]
    [SpecFact]
    public void GetKeyframes_returns_computed_offsets_in_both_input_forms()
    {
        using var page = NewPage();

        page.Run("""
            function show(effect) {
                return effect.getKeyframes().map(k => [k.offset, k.computedOffset, k.easing, k.composite, k.opacity, k.backgroundColor].join('/')).join(' ');
            }
            log(show(new KeyframeEffect(el, [{ opacity: 0 }, { opacity: 0.5, offset: 0.8, easing: 'steps(2)' }, { opacity: 1, composite: 'add' }])));
            log(show(new KeyframeEffect(el, { opacity: [0, 1], backgroundColor: ['red', 'green', 'blue'], easing: 'ease' })));
            var effect = new KeyframeEffect(el, null);
            effect.setKeyframes({ opacity: '0.25' });
            log(show(effect));
            log(new KeyframeEffect(el, { cssFloat: ['left', 'right'] }).getKeyframes()[0].cssFloat);
            """);

        page.Log.Should().Equal(
            "/0/linear/auto/0/ 0.8/0.8/steps(2)/auto/0.5/ /1/linear/add/1/",
            "/0/ease/auto/0/red /0.5/ease/auto//green /1/ease/auto/1/blue",
            "/1/linear/auto/0.25/",
            "left");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#processing-a-keyframes-argument", section: "6.6.4")]
    [SpecFact]
    public void Invalid_keyframes_and_options_throw_TypeError_or_SyntaxError()
    {
        using var page = NewPage();

        page.Run("""
            log(errorName(() => el.animate([{ opacity: 0, offset: 0.6 }, { opacity: 1, offset: 0.2 }])));
            log(errorName(() => el.animate([{ opacity: 0, offset: 2 }])));
            log(errorName(() => el.animate([{ opacity: 0, easing: 'nope' }])));
            log(errorName(() => el.animate({ opacity: [0, 1], easing: ['linear', 'nope', 'ease'] })));
            log(errorName(() => el.animate([{ opacity: 0, composite: 'mix' }])));
            log(errorName(() => el.animate([1, 2])));
            log(errorName(() => el.animate(5)));
            log(errorName(() => el.animate(null, { pseudoElement: 'before' })));
            log(errorName(() => el.animate(null, { composite: 'auto' })));
            log(el.animate(null, { pseudoElement: ':before' }).effect.pseudoElement);
            """);

        page.Log.Should().Equal(
            "TypeError", "TypeError", "TypeError", "TypeError", "TypeError", "TypeError", "TypeError",
            "SyntaxError", "TypeError", "::before");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#dom-animatable-getanimations", section: "6.3")]
    [SpecFact]
    public void GetAnimations_lists_relevant_animations_in_composite_order()
    {
        using var page = NewPage();

        page.Run("""
            var child = document.createElement('span');
            el.appendChild(child);
            var host = document.createElement('section');
            document.body.appendChild(host);
            var shadow = host.attachShadow({ mode: 'open' });
            var inner = document.createElement('p');
            shadow.appendChild(inner);
            var a = fade(), b = child.animate({ opacity: [0, 1] }, 1000), c = fade(), d = inner.animate({ opacity: [0, 1] }, 1000);
            var before = el.animate({ opacity: [0, 1] }, { duration: 1000, pseudoElement: '::before' });
            log(el.getAnimations().map(x => x === a ? 'a' : x === c ? 'c' : '?').join(''));
            log(el.getAnimations({ subtree: true }).length);
            log(el.getAnimations({ pseudoElement: '::before' })[0] === before);
            log(document.getAnimations().length + ',' + shadow.getAnimations().length + ',' + (shadow.getAnimations()[0] === d));
            c.cancel();
            log(el.getAnimations().length + ',' + document.getAnimations().length);
            log(errorName(() => el.getAnimations({ pseudoElement: 'x' })));
            """);

        page.Log.Should().Equal("ac", "4", "true", "4,1,true", "1,3", "SyntaxError");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#processing-a-keyframes-argument", section: "6.6.4")]
    [SpecFact]
    public void Keyframe_lists_longer_than_the_limit_throw_RangeError_and_close_the_iterator()
    {
        using var page = NewPage();

        page.Run("""
            var returned = false, pulled = 0;
            var endless = { [Symbol.iterator]() { return { next() { pulled++; return { done: false, value: { opacity: 0 } }; }, return() { returned = true; return {}; } }; } };
            log(errorName(() => el.animate(endless, 1000)) + ':' + returned + ':' + pulled);
            log(errorName(() => el.animate({ opacity: endless }, 1000)));
            var atLimit = [];
            for (var i = 0; i < 10000; i++) { atLimit.push({ opacity: i % 2 }); }
            log(el.animate(atLimit, 1000).effect.getKeyframes().length);
            """);

        page.Log.Should().Equal("RangeError:true:10001", "RangeError", "10000");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#dom-animatable-getanimations", section: "6.3")]
    [SpecFact]
    public void GetAnimations_with_subtree_handles_a_very_deep_tree()
    {
        using var page = NewPage();

        page.Run("""
            var node = el;
            for (var i = 0; i < 20000; i++) { var next = document.createElement('div'); node.appendChild(next); node = next; }
            node.animate({ opacity: [0, 1] }, 1000);
            log(el.getAnimations({ subtree: true }).length + ',' + document.getAnimations().length);
            """);

        page.Log.Should().Equal("1,1");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#removing-replaced-animations", section: "5.5")]
    [SpecFact]
    public void Replaced_animations_are_removed_unless_persisted()
    {
        using var page = NewPage();
        page.Run("""
            var first = fade({ duration: 100, fill: 'forwards' });
            var kept = fade({ duration: 100, fill: 'forwards' });
            var last = fade({ duration: 100, fill: 'forwards' });
            kept.persist();
            first.onremove = e => log('remove:' + e.type + ':' + first.replaceState);
            """);

        page.Session.PumpFrame(50);
        page.Session.PumpFrame(200);
        page.Run("log(first.replaceState + ',' + kept.replaceState + ',' + last.replaceState + ',' + el.getAnimations().length)");

        page.Log.Should().Equal("remove:remove:removed", "removed,persisted,active,2");
    }

    [Spec("web-animations-2", "https://drafts.csswg.org/web-animations-2/#dom-animation-overallprogress", section: "6.4")]
    [SpecFact]
    public void OverallProgress_and_timeline_play_follow_the_current_time()
    {
        using var page = NewPage();
        page.Run("""
            var a = document.timeline.play(new KeyframeEffect(el, { opacity: [0, 1] }, { duration: 400, iterations: 2 }));
            log(a instanceof Animation && a.timeline === document.timeline && a.pending);
            log(new Animation().overallProgress);
            """);
        page.Session.PumpFrame(100);
        page.Session.PumpFrame(300);

        page.Run("log(a.overallProgress)");

        page.Log.Should().Equal("true", "null", "0.25");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#the-animation-interface", section: "6.4")]
    [SpecFact]
    public void Effect_and_timeline_attributes_can_be_replaced()
    {
        using var page = NewPage();

        page.Run("""
            var a = new Animation(null, null);
            log(a.effect + ',' + a.timeline + ',' + a.playState);
            var effect = new KeyframeEffect(el, { opacity: [0, 1] }, 1000);
            a.effect = effect;
            a.timeline = document.timeline;
            a.startTime = document.timeline.currentTime;
            log((a.effect === effect) + ',' + (a.timeline === document.timeline) + ',' + a.playState);
            var copy = new KeyframeEffect(effect);
            log((copy.target === el) + ',' + copy.getTiming().duration + ',' + copy.getKeyframes().length);
            a.id = 'spin';
            log(a.id);
            """);

        page.Log.Should().Equal("null,null,idle", "true,true,running", "true,1000,2", "spin");
    }
}
