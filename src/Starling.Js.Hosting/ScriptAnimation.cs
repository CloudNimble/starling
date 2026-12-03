// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using Starling.Bindings;
using Starling.Dom;

namespace Starling.Js.Hosting;

public sealed class ScriptAnimationSet
{
    private readonly List<ScriptAnimation> _animations = [];

    public ScriptAnimation Animate(IAnimationHost? host, Element element,
        IReadOnlyList<AnimationKeyframeSpec> keyframes, AnimationEffectTimingSpec timing)
    {
        var animation = new ScriptAnimation(host, element, host?.Animate(element, keyframes, timing) ?? -1, timing);
        _animations.Add(animation);
        return animation;
    }

    public IEnumerable<ScriptAnimation> GetAnimations(Element? element)
    {
        foreach (var animation in _animations)
        {
            if (!animation.Canceled && (element is null || ReferenceEquals(animation.Element, element)))
            {
                yield return animation;
            }
        }
    }
}

public sealed class ScriptAnimation
{
    private readonly IAnimationHost? _host;
    private readonly int _animationId;
    private readonly AnimationEffectTimingSpec _timing;
    private double _rate = 1;
    private Action? _onFinish;
    private Action? _onCancel;
    private bool _cancelDelivered;

    internal ScriptAnimation(IAnimationHost? host, Element element, int animationId, AnimationEffectTimingSpec timing)
    {
        _host = host;
        Element = element;
        _animationId = animationId;
        _timing = timing;
    }

    internal Element Element
    {
        get;
    }
    public bool Canceled
    {
        get; private set;
    }
    public bool Finished
    {
        get; private set;
    }

    public string Id => _animationId < 0 ? "" : _animationId.ToString(CultureInfo.InvariantCulture);
    public string PlayState => _host?.PlayState(_animationId) ?? (Canceled ? "idle" : Finished ? "finished" : "running");
    public double StartTime => _host?.TimelineNow ?? 0;
    public double CurrentTime
    {
        get => _host?.CurrentTime(_animationId) ?? 0;
        set => _host?.SetCurrentTime(_animationId, value);
    }

    public double PlaybackRate
    {
        get => _host?.PlaybackRate(_animationId) ?? _rate;
        set
        {
            if (value < 0)
            {
                throw DomException.Create("NotSupportedError", "negative playbackRate is not supported");
            }

            _rate = value;
            _host?.SetPlaybackRate(_animationId, value);
        }
    }

    public void Observe(Action onFinish, Action onCancel)
    {
        _onFinish = onFinish;
        _onCancel = onCancel;
        _host?.Observe(_animationId, onFinish, onCancel);
    }

    public void Play()
    {
        Canceled = false;
        Finished = false;
        _cancelDelivered = false;
        _host?.Play(_animationId);
    }

    public void Pause() => _host?.Pause(_animationId);
    public void Reverse() => _host?.Play(_animationId);

    public void Cancel()
    {
        var wasCanceled = Canceled;
        Canceled = true;
        Finished = false;
        if (_host is not null)
        {
            _host.Cancel(_animationId);
        }
        else if (!wasCanceled)
        {
            _onCancel?.Invoke();
        }
    }

    public void Finish()
    {
        if (PlaybackRate == 0)
        {
            throw DomException.Create("InvalidStateError", "Cannot finish an Animation with a playbackRate of 0.");
        }

        if (double.IsInfinity(_timing.Iterations))
        {
            throw DomException.Create("InvalidStateError", "Cannot finish an Animation with an infinite target effect end.");
        }

        if (_host is not null)
        {
            _host.Finish(_animationId);
        }
        else if (!Finished)
        {
            _onFinish?.Invoke();
        }

        Finished = true;
    }

    public void MarkFinished() => Finished = true;

    public bool TryMarkCanceled()
    {
        if (_cancelDelivered)
        {
            return false;
        }

        _cancelDelivered = true;
        Canceled = true;
        Finished = false;
        return true;
    }
}
