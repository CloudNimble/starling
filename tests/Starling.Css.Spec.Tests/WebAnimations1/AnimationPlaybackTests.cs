// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Css.WebAnimations;
using Starling.Dom;

namespace Starling.Css.Spec.Tests.WebAnimations1;

/// <summary>
/// The Web Animations 1 animation model (§4.4): pending play and pause tasks,
/// the hold time, seeking, finishing, canceling, reversing, the ready and
/// finished promises, playback events and replacement.
/// </summary>
[TestClass]
[Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/", section: "4.4")]
public sealed class AnimationPlaybackTests
{
    private readonly DocumentAnimations _document = new();
    private readonly List<string> _events = [];

    public AnimationPlaybackTests()
    {
        _document.EventDispatcher = record => _events.Add($"{record.Type}@{record.CurrentTime?.ToString() ?? "null"}");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#playing-an-animation-section", section: "4.4.8")]
    [SpecFact]
    public void Play_waits_for_the_next_frame_and_starts_at_its_time()
    {
        Frame(100);
        var (animation, element) = Fade();

        animation.Play();

        animation.Pending.Should().BeTrue();
        animation.PlayState.Should().Be(AnimationPlayState.Running);
        animation.StartTime.Should().BeNull();
        animation.CurrentTime.Should().Be(0);
        animation.Ready.State.Should().Be(AnimationPromiseState.Pending);

        Frame(150);
        animation.Pending.Should().BeFalse();
        animation.StartTime.Should().Be(150);
        animation.Ready.State.Should().Be(AnimationPromiseState.Fulfilled);

        Frame(650);
        animation.CurrentTime.Should().Be(500);
        Opacity(element).Should().BeApproximately(0.5, 1e-9);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#pausing-an-animation-section", section: "4.4.10")]
    [SpecFact]
    public void Pause_holds_the_current_time_and_play_resumes_from_it()
    {
        var (animation, element) = Running();
        Frame(250);

        animation.Pause();
        animation.PlayState.Should().Be(AnimationPlayState.Paused);
        animation.Pending.Should().BeTrue();
        Frame(300);
        animation.CurrentTime.Should().Be(300);

        Frame(900);
        animation.CurrentTime.Should().Be(300);
        Opacity(element).Should().BeApproximately(0.3, 1e-9);

        animation.Play();
        Frame(1000);
        Frame(1100);
        animation.CurrentTime.Should().Be(400);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#setting-the-current-time-of-an-animation", section: "4.4.4")]
    [SpecFact]
    public void Setting_the_current_time_seeks_and_completes_a_pending_pause()
    {
        var (animation, element) = Running();
        Frame(100);

        animation.TrySetCurrentTime(750).Should().BeTrue();
        animation.CurrentTime.Should().Be(750);
        Frame(200);
        animation.CurrentTime.Should().Be(850);

        animation.Pause();
        animation.TrySetCurrentTime(250);
        animation.Pending.Should().BeFalse();
        animation.Ready.State.Should().Be(AnimationPromiseState.Fulfilled);
        Frame(500);
        Opacity(element).Should().BeApproximately(0.25, 1e-9);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#setting-the-current-time-of-an-animation", section: "4.4.4")]
    [SpecFact]
    public void Clearing_a_resolved_current_time_is_rejected()
    {
        var (animation, _) = Running();

        animation.TrySetCurrentTime(null).Should().BeFalse();

        animation.CurrentTime.Should().Be(0);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#canceling-an-animation-section", section: "4.4.11")]
    [SpecFact]
    public void Cancel_rejects_the_promises_fires_cancel_and_stops_the_effect()
    {
        var (animation, element) = Running();
        Frame(500);
        var finished = animation.Finished;
        animation.Pause();
        var ready = animation.Ready;

        animation.Cancel();

        animation.PlayState.Should().Be(AnimationPlayState.Idle);
        animation.CurrentTime.Should().BeNull();
        finished.State.Should().Be(AnimationPromiseState.Rejected);
        ready.State.Should().Be(AnimationPromiseState.Rejected);
        animation.Finished.Should().NotBeSameAs(finished);
        animation.Finished.State.Should().Be(AnimationPromiseState.Pending);
        _document.Sample(element, pseudoElement: null, PropertyId.Opacity, underlying: null, resolve: null).Should().BeNull();

        Frame(600);
        _events.Should().Equal("cancel@null");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#playing-an-animation-section", section: "4.4.8")]
    [SpecFact]
    public void Play_after_cancel_restarts_from_zero()
    {
        var (animation, _) = Running();
        Frame(500);
        animation.Cancel();

        animation.Play();
        Frame(600);
        Frame(700);

        animation.CurrentTime.Should().Be(100);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#finishing-an-animation-section", section: "4.4.15")]
    [SpecFact]
    public void Finish_seeks_to_the_end_and_resolves_finished_at_once()
    {
        var (animation, element) = Running(new OptionalEffectTiming { Fill = FillMode.Forwards });
        Frame(100);

        animation.Finish();

        animation.PlayState.Should().Be(AnimationPlayState.Finished);
        animation.CurrentTime.Should().Be(1000);
        animation.Finished.State.Should().Be(AnimationPromiseState.Fulfilled);
        Opacity(element).Should().BeApproximately(1, 1e-9);
        _events.Should().BeEmpty();

        Frame(200);
        _events.Should().Equal("finish@1000");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#finishing-an-animation-section", section: "4.4.15")]
    [SpecFact]
    public void Finish_throws_InvalidStateError_for_zero_rate_or_infinite_end()
    {
        var (zero, _) = Running();
        zero.SetPlaybackRate(0);
        var (infinite, _) = Running(new OptionalEffectTiming { Iterations = double.PositiveInfinity });

        AssertInvalidState(zero.Finish);
        AssertInvalidState(infinite.Finish);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#updating-the-finished-state", section: "4.4.14")]
    [SpecFact]
    public void Reaching_the_end_resolves_finished_in_a_microtask_then_fires_finish()
    {
        var (animation, _) = Running();
        var order = new List<string>();
        animation.Finished.WhenSettled(_ => order.Add("promise"));
        _document.EventDispatcher = record => order.Add(record.Type);

        _document.AdvanceClock(FrameClockSource.Host, 1200);
        _document.UpdateAnimations();
        animation.PlayState.Should().Be(AnimationPlayState.Finished);
        animation.CurrentTime.Should().Be(1000);
        animation.Finished.State.Should().Be(AnimationPromiseState.Pending);

        _document.RunMicrotasks();
        _document.DispatchPendingEvents();

        order.Should().Equal("promise", "finish");
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#updating-the-finished-state", section: "4.4.14")]
    [SpecFact]
    public void Seeking_back_from_finished_replaces_the_finished_promise()
    {
        var (animation, _) = Running();
        animation.Finish();
        var first = animation.Finished;

        animation.TrySetCurrentTime(500);

        animation.Finished.Should().NotBeSameAs(first);
        animation.Finished.State.Should().Be(AnimationPromiseState.Pending);
        first.State.Should().Be(AnimationPromiseState.Fulfilled);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#playing-an-animation-section", section: "4.4.8")]
    [SpecFact]
    public void Play_on_a_finished_animation_rewinds_to_the_start()
    {
        var (animation, _) = Running();
        animation.Finish();

        animation.Play();

        animation.CurrentTime.Should().Be(0);
        animation.PlayState.Should().Be(AnimationPlayState.Running);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#playing-an-animation-section", section: "4.4.8")]
    [SpecFact]
    public void Play_with_a_negative_rate_and_infinite_end_throws_InvalidStateError()
    {
        var (animation, _) = Fade(new OptionalEffectTiming { Iterations = double.PositiveInfinity });
        animation.SetPlaybackRate(-1);

        AssertInvalidState(animation.Play);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#reversing-an-animation-section", section: "4.4.18")]
    [SpecFact]
    public void Reverse_flips_the_rate_on_the_next_frame()
    {
        var (animation, _) = Running();
        Frame(400);

        animation.Reverse();
        animation.PlaybackRate.Should().Be(1);
        animation.EffectivePlaybackRate.Should().Be(-1);
        Frame(400);
        animation.PlaybackRate.Should().Be(-1);
        Frame(500);

        animation.CurrentTime.Should().Be(300);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#reversing-an-animation-section", section: "4.4.18")]
    [SpecFact]
    public void Reverse_without_a_timeline_throws_InvalidStateError()
    {
        var (animation, _) = Fade();
        animation.SetTimeline(null);

        AssertInvalidState(animation.Reverse);
        animation.PlaybackRate.Should().Be(1);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#seamlessly-updating-the-playback-rate-of-an-animation", section: "4.4.16")]
    [SpecFact]
    public void UpdatePlaybackRate_keeps_the_current_time_continuous()
    {
        var (animation, _) = Running();
        Frame(400);

        animation.UpdatePlaybackRate(2);
        animation.CurrentTime.Should().Be(400);
        Frame(400);
        Frame(500);

        animation.PlaybackRate.Should().Be(2);
        animation.CurrentTime.Should().Be(600);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#pausing-an-animation-section", section: "4.4.10")]
    [SpecFact]
    public void Pause_with_negative_rate_and_infinite_end_throws_InvalidStateError()
    {
        var (animation, _) = Fade(new OptionalEffectTiming { Iterations = double.PositiveInfinity });
        animation.SetPlaybackRate(-1);

        AssertInvalidState(animation.Pause);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#removing-replaced-animations", section: "5.5")]
    [SpecFact]
    public void A_finished_filling_animation_covered_by_a_later_one_is_removed()
    {
        var element = new Element("div");
        var first = Start(element, new OptionalEffectTiming { Fill = FillMode.Forwards });
        var second = Start(element, new OptionalEffectTiming { Fill = FillMode.Forwards });
        var kept = Start(element, new OptionalEffectTiming { Fill = FillMode.Forwards });
        first.Finish();
        second.Finish();
        second.Persist();
        kept.Finish();

        Frame(10);

        first.ReplaceState.Should().Be(AnimationReplaceState.Removed);
        second.ReplaceState.Should().Be(AnimationReplaceState.Persisted);
        kept.ReplaceState.Should().Be(AnimationReplaceState.Active);
        _events.Should().Contain("remove@1000");
        _document.GetAnimations((_, _) => true).Should().Equal(second, kept);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#the-effect-value-of-a-keyframe-animation-effect", section: "5.3.4")]
    [SpecFact]
    public void Add_composite_sums_with_the_underlying_value()
    {
        var element = new Element("div");
        var keyframes = KeyframeList.Create(
        [
            new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("width", "0px")]),
            new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("width", "100px")]),
        ], out _);
        var effect = new KeyframeEffect(element, keyframes, Timing(new OptionalEffectTiming()))
        {
            Composite = CompositeOperation.Add,
        };
        var animation = new WebAnimation(_document, effect, _document.Timeline);
        animation.Play();
        Frame(0);
        Frame(500);

        var width = _document.Sample(element, pseudoElement: null, PropertyId.Width, new CssLength(10, CssLengthUnit.Px), resolve: null);

        width.Should().BeOfType<CssLength>().Which.Value.Should().BeApproximately(60, 1e-9);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#dom-keyframeeffect-pseudoelement", section: "6.6")]
    [SpecFact]
    public void A_pseudo_element_effect_animates_only_that_pseudo_element()
    {
        var element = new Element("div");
        var keyframes = KeyframeList.Create(
            [
                new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("opacity", "0.25")]),
                new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("opacity", "0.25")]),
            ], out _);
        var effect = new KeyframeEffect(element, keyframes, Timing(new OptionalEffectTiming())) { PseudoElement = "::before" };
        new WebAnimation(_document, effect, _document.Timeline).Play();
        Frame(0);
        Frame(100);

        var before = _document.Sample(element, "::before", PropertyId.Opacity, new CssNumber(1), resolve: null);
        var own = _document.Sample(element, pseudoElement: null, PropertyId.Opacity, new CssNumber(1), resolve: null);

        before.Should().BeOfType<CssNumber>().Which.Value.Should().BeApproximately(0.25, 1e-9);
        own.Should().BeNull();
        _document.AnimatesPseudoElement(element).Should().BeTrue();
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#the-effect-value-of-a-keyframe-animation-effect", section: "5.3.4")]
    [SpecFact]
    public void A_missing_end_keyframe_takes_the_underlying_value()
    {
        var element = new Element("div");
        var keyframes = KeyframeList.Create(
            [new KeyframeInput(0, Easing.Linear, null, [KeyframeProperty.Parse("opacity", "0")])], out _);
        var animation = new WebAnimation(_document, new KeyframeEffect(element, keyframes, Timing(new OptionalEffectTiming())), _document.Timeline);
        animation.Play();
        Frame(0);
        Frame(250);

        var opacity = _document.Sample(element, pseudoElement: null, PropertyId.Opacity, new CssNumber(0.8), resolve: null);

        opacity.Should().BeOfType<CssNumber>().Which.Value.Should().BeApproximately(0.2, 1e-9);
    }

    [Spec("web-animations-1", "https://www.w3.org/TR/web-animations-1/#the-effect-value-of-a-keyframe-animation-effect", section: "5.3.4")]
    [SpecFact]
    public void Later_animations_composite_over_earlier_ones()
    {
        var element = new Element("div");
        var under = Start(element, new OptionalEffectTiming());
        var over = Start(element, new OptionalEffectTiming());
        over.TrySetCurrentTime(400);
        Frame(500);

        _document.AnimationsTargeting(element).Should().Equal(under, over);
        Opacity(element).Should().BeApproximately(0.9, 1e-9);
    }

    private (WebAnimation Animation, Element Element) Fade(OptionalEffectTiming? timing = null)
    {
        var element = new Element("div");
        var keyframes = KeyframeList.Create(
        [
            new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("opacity", "0")]),
            new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("opacity", "1")]),
        ], out var error);
        error.Should().BeNull();
        var effect = new KeyframeEffect(element, keyframes, Timing(timing ?? new OptionalEffectTiming()));
        return (new WebAnimation(_document, effect, _document.Timeline), element);
    }

    private (WebAnimation Animation, Element Element) Running(OptionalEffectTiming? timing = null)
    {
        var (animation, element) = Fade(timing);
        animation.Play();
        Frame(_document.Now);
        return (animation, element);
    }

    private WebAnimation Start(Element element, OptionalEffectTiming timing)
    {
        var keyframes = KeyframeList.Create(
        [
            new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("opacity", "0")]),
            new KeyframeInput(null, Easing.Linear, null, [KeyframeProperty.Parse("opacity", "1")]),
        ], out _);
        var animation = new WebAnimation(_document, new KeyframeEffect(element, keyframes, Timing(timing)), _document.Timeline);
        animation.Play();
        Frame(_document.Now);
        return animation;
    }

    private static EffectTiming Timing(OptionalEffectTiming update)
    {
        var timing = EffectTiming.Default.With(
            update with { Duration = update.Duration ?? new IterationDuration.Milliseconds(1000) }, out var error);
        error.Should().BeNull();
        return timing;
    }

    private void Frame(double time)
    {
        _document.AdvanceClock(FrameClockSource.Host, time);
        _document.UpdateAnimations();
        _document.RunMicrotasks();
        _document.DispatchPendingEvents();
    }

    private double Opacity(Element element)
        => ((CssNumber)_document.Sample(element, pseudoElement: null, PropertyId.Opacity, underlying: null, resolve: null)!).Value;

    private static void AssertInvalidState(Action action)
        => action.Should().Throw<DomException>().Which.Name.Should().Be("InvalidStateError");
}
