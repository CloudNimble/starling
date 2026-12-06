// SPDX-License-Identifier: Apache-2.0
using Starling.Bindings;
using Starling.Dom;
namespace Starling.Js.Hosting;

public readonly record struct IntersectionEntry(Element Target, bool Intersecting, double Ratio, ViewportRect Bounds, ViewportRect Intersection, ViewportRect RootBounds);
public sealed class IntersectionObserver(Element? root, string rootMargin, IReadOnlyList<double> thresholds)
{
    private readonly List<Element> _targets = new();
    // Last threshold bucket reported per target. -1 means "never reported", so
    // the first observation always fires (matching browser behavior). Shared by
    // the host-driven and pump-front delivery paths so neither double-reports.
    private readonly Dictionary<Element, int> _lastBucket = new(ReferenceEqualityComparer.Instance);
    public Element? Root { get; } = root;
    public string RootMargin { get; } = rootMargin;
    public IReadOnlyList<double> Thresholds { get; } = ValidateThresholds(thresholds);

    private static double[] ValidateThresholds(IReadOnlyList<double> thresholds)
    {
        var values = thresholds.ToArray();
        foreach (double value in values)
        {
            if (!double.IsFinite(value) || value is < 0 or > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(thresholds), "IntersectionObserver: threshold values must be in [0, 1]");
            }
        }

        return values;
    }

    public void Observe(Element target)
    {
        foreach (var t in _targets)
        {
            if (ReferenceEquals(t, target))
            {
                return;
            }
        }

        _targets.Add(target);
        // A re-observed target gets a fresh initial notification.
        _lastBucket[target] = -1;
    }

    public void Unobserve(Element target)
    {
        for (var i = 0; i < _targets.Count; i++)
        {
            if (ReferenceEquals(_targets[i], target))
            {
                _targets.RemoveAt(i);
                break;
            }
        }

        _lastBucket.Remove(target);
    }

    public void Disconnect()
    {
        _targets.Clear();
        _lastBucket.Clear();
    }
    public bool HasPending(ViewportRect viewport, ILayoutHost? host)
    {
        foreach (var target in _targets)
        {
            var bucket = ComputeBucket(host, viewport, target, out _, out _, out _, out _);
            if (!_lastBucket.TryGetValue(target, out var last) || last != bucket)
            {
                return true;
            }
        }
        return false;
    }
    public IReadOnlyList<IntersectionEntry> Gather(ViewportRect viewport, ILayoutHost? host)
    {
        if (_targets.Count == 0)
        {
            return [];
        }

        var rootRect = ResolveRoot(host, viewport);
        List<IntersectionEntry> entries = [];
        foreach (var target in _targets)
        {
            var bucket = ComputeBucket(host, viewport, target, out var intersecting, out var ratio, out var bounds, out var inter);
            if (_lastBucket.TryGetValue(target, out var last) && last == bucket)
            {
                continue;
            }

            _lastBucket[target] = bucket;
            entries.Add(new(target, intersecting, ratio, bounds, inter, rootRect));
        }

        return entries;
    }
    private ViewportRect ResolveRoot(ILayoutHost? host, ViewportRect viewport)
        => Root is { } r && host is not null && host.TryGetBoundingClientRect(r, out var rr)
            ? rr
            : viewport;

    /// <summary>Geometry + threshold bucket for a target against the root region.
    /// The bucket is the count of configured thresholds the current ratio meets;
    /// it changes whenever the target crosses a threshold, which is exactly when
    /// the spec queues a new entry. With no layout host at all (e.g. a non-laid-out
    /// test realm) the target is treated as fully on-screen so content gated on the
    /// observer firing still appears.</summary>
    private int ComputeBucket(ILayoutHost? host, ViewportRect viewport, Element target,
        out bool intersecting, out double ratio, out ViewportRect bounds, out ViewportRect inter)
    {
        bounds = default;
        inter = default;
        ratio = 0;
        intersecting = false;

        if (host is null)
        {
            // No layout available: treat the target as on-screen so one-shot
            // "render the whole page" contexts still fire the observer.
            ratio = 1.0;
            intersecting = true;
            return BucketFor(ratio);
        }
        if (!host.TryGetBoundingClientRect(target, out bounds))
        {
            return 0; // laid-out host, but this target has no box yet → not intersecting
        }

        var root = ResolveRoot(host, viewport);
        var ix = Math.Max(bounds.Left, root.Left);
        var iy = Math.Max(bounds.Top, root.Top);
        var ax = Math.Min(bounds.Right, root.Right);
        var ay = Math.Min(bounds.Bottom, root.Bottom);
        var iw = Math.Max(0, ax - ix);
        var ih = Math.Max(0, ay - iy);
        var interArea = iw * ih;
        inter = new ViewportRect(ix, iy, iw, ih);

        var targetArea = bounds.Width * bounds.Height;
        ratio = targetArea > 0 ? interArea / targetArea : (interArea > 0 ? 1 : 0);

        // A target "is intersecting" once it meets the smallest configured
        // threshold. A threshold of 0 means any non-zero overlap.
        var minThreshold = double.MaxValue;
        foreach (var t in Thresholds)
        {
            if (t < minThreshold)
            {
                minThreshold = t;
            }
        }

        if (minThreshold == double.MaxValue)
        {
            minThreshold = 0;
        }

        intersecting = interArea > 0 && ratio + 1e-9 >= minThreshold;

        return intersecting ? BucketFor(ratio) : 0;
    }

    private int BucketFor(double ratio)
    {
        var bucket = 0;
        foreach (var t in Thresholds)
        {
            if (ratio + 1e-9 >= t)
            {
                bucket++;
            }
        }

        return Math.Max(bucket, 1);
    }
}
