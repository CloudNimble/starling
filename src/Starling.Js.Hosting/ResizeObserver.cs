// SPDX-License-Identifier: Apache-2.0
using Starling.Bindings;
using Starling.Dom;

namespace Starling.Js.Hosting;

public enum ResizeBox
{
    Content, Border, DevicePixelContent
}

public sealed class ResizeObserverSize(double inlineSize, double blockSize)
{
    public double InlineSize { get; } = inlineSize;
    public double BlockSize { get; } = blockSize;
}

/// <summary>Resize Observer 1 §3.4.4 <c>contentRect</c>: the content box in CSS px,
/// relative to the padding box's top-left corner.</summary>
public readonly record struct ContentBoxRect(double X, double Y, double Width, double Height);

/// <summary>Resize Observer 1 §3.4.4. Sizes use horizontal writing mode: the
/// inline size is the width.</summary>
public sealed class ResizeObserverEntry
{
    internal ResizeObserverEntry(Element target, BoxSizes sizes, double devicePixelRatio)
    {
        Target = target;
        ContentRect = new ContentBoxRect(sizes.PaddingLeft, sizes.PaddingTop, sizes.ContentWidth, sizes.ContentHeight);
        BorderBoxSize = ResizeObserver.Measure(ResizeBox.Border, sizes, devicePixelRatio);
        ContentBoxSize = ResizeObserver.Measure(ResizeBox.Content, sizes, devicePixelRatio);
        DevicePixelContentBoxSize = ResizeObserver.Measure(ResizeBox.DevicePixelContent, sizes, devicePixelRatio);
    }

    public Element Target { get; }
    public ContentBoxRect ContentRect { get; }
    public ResizeObserverSize BorderBoxSize { get; }
    public ResizeObserverSize ContentBoxSize { get; }
    public ResizeObserverSize DevicePixelContentBoxSize { get; }
}

/// <summary>One observer's part of the Resize Observer 1 §3.4 processing model.
/// The caller runs the loop across all observers of a document.</summary>
public sealed class ResizeObserver
{
    private sealed class Observation(Element target, ResizeBox box)
    {
        public Element Target { get; } = target;
        public ResizeBox Box { get; } = box;
        // Null is the initial (-1, -1), which no box size equals.
        public ResizeObserverSize? LastReported;
        public BoxSizes Gathered;
    }

    private readonly List<Observation> _targets = [];
    private readonly List<Observation> _active = [];

    public void Observe(Element target, ResizeBox box)
    {
        Unobserve(target);
        _targets.Add(new Observation(target, box));
    }

    public void Unobserve(Element target)
    {
        _targets.RemoveAll(o => ReferenceEquals(o.Target, target));
        _active.RemoveAll(o => ReferenceEquals(o.Target, target));
    }

    public void Disconnect()
    {
        _targets.Clear();
        _active.Clear();
        HasSkipped = false;
    }

    /// <summary>True when an observed target has not been reported yet.</summary>
    public bool HasUnreported => _targets.Exists(o => o.LastReported is null);

    public bool HasActive => _active.Count > 0;

    public bool HasSkipped { get; private set; }

    /// <summary>§3.4.1 for this observer. <paramref name="measure"/> returns a
    /// target's sizes; zeros for a target without a box. The sizes are kept for
    /// the broadcast, so later layout changes wait for the next gather.</summary>
    public void Gather(int depth, Func<Element, BoxSizes> measure, double devicePixelRatio)
    {
        ArgumentNullException.ThrowIfNull(measure);
        _active.Clear();
        HasSkipped = false;
        foreach (var observation in _targets)
        {
            var sizes = measure(observation.Target);
            var current = Measure(observation.Box, sizes, devicePixelRatio);
            if (observation.LastReported is { } last && last.InlineSize == current.InlineSize && last.BlockSize == current.BlockSize)
            {
                continue;
            }

            observation.Gathered = sizes;
            if (DepthOf(observation.Target) > depth)
            {
                _active.Add(observation);
            }
            else
            {
                HasSkipped = true;
            }
        }
    }

    /// <summary>§3.4.5 for this observer: the entries to deliver, with each
    /// observation's last reported size updated. Clears the active list.</summary>
    public IReadOnlyList<ResizeObserverEntry> TakeActive(double devicePixelRatio, out int shallowestDepth)
    {
        shallowestDepth = int.MaxValue;
        var entries = new ResizeObserverEntry[_active.Count];
        for (var i = 0; i < _active.Count; i++)
        {
            var observation = _active[i];
            entries[i] = new ResizeObserverEntry(observation.Target, observation.Gathered, devicePixelRatio);
            observation.LastReported = observation.Box switch
            {
                ResizeBox.Border => entries[i].BorderBoxSize,
                ResizeBox.DevicePixelContent => entries[i].DevicePixelContentBoxSize,
                _ => entries[i].ContentBoxSize,
            };
            shallowestDepth = Math.Min(shallowestDepth, DepthOf(observation.Target));
        }

        _active.Clear();
        return entries;
    }

    internal static ResizeObserverSize Measure(ResizeBox box, BoxSizes sizes, double devicePixelRatio) => box switch
    {
        ResizeBox.Border => new(sizes.BorderWidth, sizes.BorderHeight),
        ResizeBox.DevicePixelContent => new(Math.Round(sizes.ContentWidth * devicePixelRatio), Math.Round(sizes.ContentHeight * devicePixelRatio)),
        _ => new(sizes.ContentWidth, sizes.ContentHeight),
    };

    // §3.4.7: the number of elements on the flat-tree path to the root.
    private static int DepthOf(Node node)
    {
        var depth = 0;
        for (Node? n = node; n is not null; n = n is ShadowRoot root ? root.Host : n.ParentNode)
        {
            if (n is Element)
            {
                depth++;
            }
        }

        return depth;
    }
}
