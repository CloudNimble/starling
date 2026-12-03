using Starling.Dom;

// Lives in the engine-neutral seam project but keeps the Starling.Bindings
// namespace (like ILayoutHost) so both JS backends and the engine reach it
// without referencing each other. Depends only on Starling.Dom — the keyframe
// and timing payloads are neutral records, so the seam never sees a CSS type.
namespace Starling.Bindings;

/// <summary>
/// Pluggable host for the Web Animations API (<c>element.animate</c>). The JS
/// binding builds neutral keyframe + timing data and calls
/// <see cref="Animate"/>; the engine translates it into its CSS animation model,
/// persists it per-document, and renders it through the same compositor the
/// declarative <c>@keyframes</c> path uses. Playback control + readback go
/// through the returned integer handle. When no host is installed (bare unit
/// tests), the binding still exposes a spec-shaped <c>Animation</c> object whose
/// control calls are no-ops.
/// </summary>
public interface IAnimationHost
{
    /// <summary>Register a script animation on <paramref name="element"/> and
    /// return its handle. The start time is the host's current timeline value.</summary>
    int Animate(Element element, IReadOnlyList<AnimationKeyframeSpec> keyframes, AnimationEffectTimingSpec timing);

    void Play(int id);
    void Pause(int id);
    void Cancel(int id);
    void Finish(int id);

    /// <summary>currentTime (ms) for the animation, on the document timeline.</summary>
    double CurrentTime(int id);
    void SetCurrentTime(int id, double ms);

    /// <summary>Animation play state: "idle" | "running" | "paused" | "finished".</summary>
    string PlayState(int id);

    /// <summary>Animation.playbackRate (default 1; 1 when the id is unknown).</summary>
    double PlaybackRate(int id);

    /// <summary>Set Animation.playbackRate. Mid-flight changes preserve the
    /// playback head. 0 freezes playback; negative values clamp to 0 (reverse
    /// playback is unsupported — the binding rejects negatives up front).</summary>
    void SetPlaybackRate(int id, double rate);

    /// <summary>Register observers fired once when the animation transitions to
    /// finished (naturally on a tick, or via <see cref="Finish"/>) and once when
    /// it is canceled. The callbacks may run on the engine tick thread — they
    /// must only hand off (e.g. enqueue a microtask), never re-enter JS.</summary>
    void Observe(int id, Action onFinished, Action onCanceled);

    /// <summary>Current document-timeline value (ms) — backs
    /// <c>Animation.startTime</c>/<c>timeline.currentTime</c>.</summary>
    double TimelineNow { get; }
}

/// <summary>One keyframe: an offset in [0,1] plus property/value declarations
/// (kebab-case property name → CSS text). Neutral payload for the seam.</summary>
public sealed record AnimationKeyframeSpec(double Offset, IReadOnlyList<KeyValuePair<string, string>> Declarations)
{
    public static IReadOnlyList<AnimationKeyframeSpec> FromFrames(
        IReadOnlyList<(double? Offset, List<KeyValuePair<string, string>> Declarations)> frames)
    {
        var result = new List<AnimationKeyframeSpec>(frames.Count);
        for (var i = 0; i < frames.Count; i++)
        {
            var (offset, declarations) = frames[i];
            result.Add(new(Math.Clamp(offset ?? EvenOffset(i, frames.Count), 0, 1), declarations));
        }

        return result;
    }

    public static IReadOnlyList<AnimationKeyframeSpec> FromProperties(IReadOnlyList<(string Name, List<string> Values)> properties)
    {
        var count = 0;
        foreach (var (_, values) in properties)
        {
            count = Math.Max(count, values.Count);
        }

        var frames = new List<AnimationKeyframeSpec>(count);
        for (var i = 0; i < count; i++)
        {
            var declarations = new List<KeyValuePair<string, string>>(properties.Count);
            foreach (var (name, values) in properties)
            {
                if (values.Count > 0)
                {
                    declarations.Add(new(name, values[Math.Min(i, values.Count - 1)]));
                }
            }

            frames.Add(new(EvenOffset(i, count), declarations));
        }

        return frames;
    }

    private static double EvenOffset(int index, int count) => count == 1 ? 1.0 : (double)index / (count - 1);
}

/// <summary>Neutral timing payload mirroring the WAAPI <c>EffectTiming</c>
/// subset the engine consumes. Direction/Fill/Easing are CSS keyword strings
/// the engine maps to its enums.</summary>
public sealed record AnimationEffectTimingSpec(
    double DurationMs,
    double DelayMs,
    double Iterations,
    string Direction,
    string Fill,
    string Easing)
{
    public double ActiveDuration => DurationMs * (double.IsInfinity(Iterations) ? 1 : Math.Max(0, Iterations));
    public double EndTime => DelayMs + ActiveDuration;
}
