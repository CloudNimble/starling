// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.WebAnimations;

/// <summary>The state of an <see cref="AnimationPromise"/>.</summary>
public enum AnimationPromiseState { Pending, Fulfilled, Rejected }

/// <summary>
/// The engine side of an animation's <c>ready</c> or <c>finished</c> promise.
/// It fulfills with its animation or rejects with an <c>AbortError</c>.
/// Replacing a promise creates a new instance, so script sees a new promise
/// object exactly when the spec creates one. Every rejection is handled: the
/// spec marks both promises handled when it rejects them.
/// </summary>
public sealed class AnimationPromise
{
    private Action<AnimationPromise>? _settled;

    internal AnimationPromise(WebAnimation animation, AnimationPromiseState state)
    {
        Animation = animation;
        State = state;
    }

    public WebAnimation Animation { get; }

    public AnimationPromiseState State { get; private set; }

    /// <summary>Runs <paramref name="onSettled"/> once when the promise
    /// settles, or at once when it already has.</summary>
    public void WhenSettled(Action<AnimationPromise> onSettled)
    {
        ArgumentNullException.ThrowIfNull(onSettled);
        if (State != AnimationPromiseState.Pending)
        {
            onSettled(this);
            return;
        }

        _settled += onSettled;
    }

    internal void Resolve() => Settle(AnimationPromiseState.Fulfilled);

    internal void Reject() => Settle(AnimationPromiseState.Rejected);

    private void Settle(AnimationPromiseState state)
    {
        if (State != AnimationPromiseState.Pending)
        {
            return;
        }

        State = state;
        var settled = _settled;
        _settled = null;
        settled?.Invoke(this);
    }
}

/// <summary>An <c>AnimationPlaybackEvent</c> waiting in a document's pending
/// animation event queue (Web Animations 1 §4.4.18). A null
/// <see cref="ScheduledTime"/> sorts before every resolved one.</summary>
public sealed record AnimationPlaybackEventRecord(
    WebAnimation Animation,
    string Type,
    double? CurrentTime,
    double? TimelineTime,
    double? ScheduledTime);
