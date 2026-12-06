// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using Starling.Bindings;
using Starling.Dom;

namespace Starling.Js.Hosting;

/// <summary>Intersection Observer §2.2 intersection root: the implicit root
/// (the document's viewport), an explicit document, or an element.</summary>
public abstract record IntersectionRoot
{
    private IntersectionRoot()
    {
    }

    /// <summary>The viewport of the target's document.</summary>
    public sealed record Implicit : IntersectionRoot
    {
        public static Implicit Instance { get; } = new();
    }

    /// <summary>An explicit document root, which observes its viewport.</summary>
    public sealed record OfDocument(Document Document) : IntersectionRoot;

    /// <summary>An element root, which observes targets in its containing block chain.</summary>
    public sealed record OfElement(Element Element) : IntersectionRoot;
}

/// <summary>One side of a root margin: CSS px or a percentage of the root
/// intersection rectangle's width (left, right) or height (top, bottom).</summary>
public readonly record struct MarginLength(double Value, bool IsPercentage)
{
    public double Resolve(double basis) => IsPercentage ? Value / 100 * basis : Value;

    public override string ToString() => Value.ToString("R", CultureInfo.InvariantCulture) + (IsPercentage ? "%" : "px");
}

/// <summary>Intersection Observer §2.2 <c>rootMargin</c>, parsed.</summary>
public readonly record struct IntersectionMargin(MarginLength Top, MarginLength Right, MarginLength Bottom, MarginLength Left)
{
    public static IntersectionMargin Zero { get; } = new(default, default, default, default);

    /// <summary>Intersection Observer §2.2 "parse a margin": one to four
    /// absolute lengths or percentages separated by white space, expanded as
    /// the <c>margin</c> shorthand expands them. Returns false for any other input.</summary>
    public static bool TryParse(string text, out IntersectionMargin margin)
    {
        margin = Zero;
        var tokens = text.Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length is 0 or > 4)
        {
            return false;
        }

        Span<MarginLength> sides = stackalloc MarginLength[4];
        for (var i = 0; i < tokens.Length; i++)
        {
            if (!TryParseLength(tokens[i], out sides[i]))
            {
                return false;
            }
        }

        var top = sides[0];
        var right = tokens.Length > 1 ? sides[1] : top;
        var bottom = tokens.Length > 2 ? sides[2] : top;
        var left = tokens.Length > 3 ? sides[3] : right;
        margin = new IntersectionMargin(top, right, bottom, left);
        return true;
    }

    private static bool TryParseLength(string token, out MarginLength length)
    {
        length = default;
        if (token.EndsWith('%'))
        {
            if (!TryNumber(token.AsSpan(0, token.Length - 1), out var percent))
            {
                return false;
            }

            length = new MarginLength(percent, IsPercentage: true);
            return true;
        }

        var unitStart = token.Length;
        while (unitStart > 0 && char.IsAsciiLetter(token[unitStart - 1]))
        {
            unitStart--;
        }

        if (unitStart == token.Length || !TryNumber(token.AsSpan(0, unitStart), out var number))
        {
            return false;
        }

        // CSS Values 4 §6.2 absolute lengths, in px.
        double? perUnit = token[unitStart..].ToLowerInvariant() switch
        {
            "px" => 1,
            "cm" => 96 / 2.54,
            "mm" => 96 / 25.4,
            "q" => 96 / 101.6,
            "in" => 96,
            "pt" => 96 / 72d,
            "pc" => 16,
            _ => null,
        };
        if (perUnit is not { } factor)
        {
            return false;
        }

        length = new MarginLength(number * factor, IsPercentage: false);
        return true;
    }

    private static bool TryNumber(ReadOnlySpan<char> text, out double value) =>
        double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value);

    /// <summary><paramref name="rect"/> grown by these margins; percentages
    /// resolve against its own size.</summary>
    public ViewportRect Expand(ViewportRect rect)
    {
        var (x, y, width, height) = Expand(rect.X, rect.Y, rect.Width, rect.Height);
        return new ViewportRect(x, y, width, height);
    }

    /// <summary>The rect at (<paramref name="x"/>, <paramref name="y"/>) of
    /// the given size grown by these margins; percentages resolve against its own size.</summary>
    public (double X, double Y, double Width, double Height) Expand(double x, double y, double width, double height)
    {
        var top = Top.Resolve(height);
        var bottom = Bottom.Resolve(height);
        var left = Left.Resolve(width);
        var right = Right.Resolve(width);
        return (x - left, y - top, width + left + right, height + top + bottom);
    }

    public override string ToString() => $"{Top} {Right} {Bottom} {Left}";
}

/// <summary>One queued <c>IntersectionObserverEntry</c>.</summary>
public readonly record struct IntersectionEntry(
    Element Target,
    double Time,
    bool IsIntersecting,
    double Ratio,
    ViewportRect BoundingClientRect,
    ViewportRect IntersectionRect,
    ViewportRect RootBounds);

/// <summary>
/// One observer's part of the Intersection Observer §3.2.8 "run the update
/// intersection observations steps". It re-evaluates its targets only when
/// the layout host's geometry version or the viewport changed, or a target
/// has not been evaluated yet.
/// </summary>
public sealed class IntersectionObserver
{
    private sealed class Observation(Element target)
    {
        public Element Target { get; } = target;

        // -1 is the spec's initial previousThresholdIndex, which no evaluation matches.
        public int PreviousThresholdIndex = -1;
        public bool PreviousIsIntersecting;
    }

    private readonly List<Observation> _observations = [];
    private readonly double[] _thresholds;
    private (GeometryVersion Geometry, double Width, double Height)? _evaluatedAt;
    private bool _hasUnevaluated;

    /// <summary>An observer of <paramref name="root"/> that queues an entry when a target crosses one of <paramref name="thresholds"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A threshold is outside [0, 1].</exception>
    public IntersectionObserver(IntersectionRoot root, IntersectionMargin rootMargin, IntersectionMargin scrollMargin, IReadOnlyList<double> thresholds)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(thresholds);
        Root = root;
        Margin = rootMargin;
        ScrollMarginValue = scrollMargin;
        _thresholds = SortedThresholds(thresholds);
    }

    public IntersectionRoot Root { get; }

    public IntersectionMargin Margin { get; }

    /// <summary>The serialized root margin, as the <c>rootMargin</c> attribute returns it.</summary>
    public string RootMargin => Margin.ToString();

    /// <summary>Intersection Observer §2.2 <c>scrollMargin</c>: grows the
    /// clip rect of each scroll container between a target and the root.</summary>
    public IntersectionMargin ScrollMarginValue { get; }

    /// <summary>The serialized scroll margin, as the <c>scrollMargin</c> attribute returns it.</summary>
    public string ScrollMargin => ScrollMarginValue.ToString();

    /// <summary>The thresholds in ascending order; <c>[0]</c> when none were given.</summary>
    public IReadOnlyList<double> Thresholds => _thresholds;

    private static double[] SortedThresholds(IReadOnlyList<double> thresholds)
    {
        if (thresholds.Count == 0)
        {
            return [0];
        }

        var values = new double[thresholds.Count];
        for (var i = 0; i < values.Length; i++)
        {
            var value = thresholds[i];
            if (!double.IsFinite(value) || value is < 0 or > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(thresholds), "IntersectionObserver: threshold values must be in [0, 1]");
            }

            values[i] = value;
        }

        Array.Sort(values);
        return values;
    }

    public void Observe(Element target)
    {
        foreach (var observation in _observations)
        {
            if (ReferenceEquals(observation.Target, target))
            {
                return;
            }
        }

        _observations.Add(new Observation(target));
        _hasUnevaluated = true;
    }

    public void Unobserve(Element target)
        => _observations.RemoveAll(o => ReferenceEquals(o.Target, target));

    public void Disconnect() => _observations.Clear();

    /// <summary>True when an update could queue an entry: a target awaits its
    /// first evaluation, or the geometry or viewport changed since the last
    /// one. Reads no layout.</summary>
    public bool NeedsUpdate(ILayoutHost? host, double viewportWidth, double viewportHeight)
        => _observations.Count > 0
            && (_hasUnevaluated || _evaluatedAt != (Version(host), viewportWidth, viewportHeight));

    private static GeometryVersion Version(ILayoutHost? host) => host?.GeometryVersion ?? default;

    /// <summary>
    /// Evaluates the targets against the viewport of the given size and
    /// returns an entry for each whose threshold index or intersecting state
    /// changed. Without a layout host every target counts as fully visible,
    /// so content gated on the observer still appears.
    /// </summary>
    public IReadOnlyList<IntersectionEntry> Update(ILayoutHost? host, double viewportWidth, double viewportHeight, double time)
    {
        if (!NeedsUpdate(host, viewportWidth, viewportHeight))
        {
            return [];
        }

        var onlyNew = _hasUnevaluated && _evaluatedAt == (Version(host), viewportWidth, viewportHeight);
        _hasUnevaluated = false;
        var viewport = new ViewportRect(0, 0, viewportWidth, viewportHeight);
        var rootBounds = Margin.Expand(RootRect(host, viewport));
        List<IntersectionEntry>? entries = null;
        foreach (var observation in _observations.ToArray())
        {
            if (onlyNew && observation.PreviousThresholdIndex >= 0)
            {
                continue;
            }

            var entry = Evaluate(host, observation.Target, rootBounds, time);
            var thresholdIndex = ThresholdIndex(entry.Ratio);
            if (thresholdIndex == observation.PreviousThresholdIndex && entry.IsIntersecting == observation.PreviousIsIntersecting)
            {
                continue;
            }

            observation.PreviousThresholdIndex = thresholdIndex;
            observation.PreviousIsIntersecting = entry.IsIntersecting;
            (entries ??= []).Add(entry);
        }

        // Read after the evaluation: a stale layout lays out on the first
        // geometry read, which moves the version.
        _evaluatedAt = (Version(host), viewportWidth, viewportHeight);
        return entries ?? (IReadOnlyList<IntersectionEntry>)[];
    }

    /// <summary>§3.2.8 root intersection rectangle, before the margin.</summary>
    private ViewportRect RootRect(ILayoutHost? host, ViewportRect viewport) => Root switch
    {
        IntersectionRoot.OfElement { Element: var element } =>
            host is not null && host.TryGetIntersectionRootRect(element, out var rect) ? rect : default,
        _ => viewport,
    };

    private IntersectionEntry Evaluate(ILayoutHost? host, Element target, ViewportRect rootBounds, double time)
    {
        if (host is null)
        {
            return new IntersectionEntry(target, time, IsIntersecting: true, Ratio: 1, rootBounds, rootBounds, rootBounds);
        }

        var rootElement = Root is IntersectionRoot.OfElement { Element: var e } ? e : null;
        if (!SameDocument(target)
            || host.ComputeIntersection(target, rootElement, ScrollMarginValue) is not { } geometry)
        {
            return new IntersectionEntry(target, time, IsIntersecting: false, Ratio: 0, default, default, rootBounds);
        }

        var targetRect = geometry.TargetRect;
        ViewportRect? intersection = geometry.ClippedRect is { } clipped ? InclusiveIntersect(clipped, rootBounds) : null;
        var isIntersecting = intersection is not null;
        var targetArea = targetRect.Width * targetRect.Height;
        var intersectionArea = intersection is { } i ? i.Width * i.Height : 0;
        var ratio = targetArea > 0 ? intersectionArea / targetArea : isIntersecting ? 1 : 0;
        return new IntersectionEntry(target, time, isIntersecting, ratio, targetRect, intersection ?? default, rootBounds);
    }

    // §3.2.8 step 2: an explicit root observes only targets in its own document.
    private bool SameDocument(Element target) => Root switch
    {
        IntersectionRoot.OfElement { Element: var element } => ReferenceEquals(element.OwnerDocument, target.OwnerDocument),
        IntersectionRoot.OfDocument { Document: var document } => ReferenceEquals(document, target.OwnerDocument),
        _ => true,
    };

    /// <summary>The intersection of two rects, or null when they neither
    /// overlap nor share an edge.</summary>
    private static ViewportRect? InclusiveIntersect(ViewportRect a, ViewportRect b)
    {
        var left = Math.Max(a.Left, b.Left);
        var top = Math.Max(a.Top, b.Top);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        return right >= left && bottom >= top ? new ViewportRect(left, top, right - left, bottom - top) : null;
    }

    // §3.2.8: the index of the first threshold above the ratio, or the
    // threshold count when the ratio reaches the last one.
    private int ThresholdIndex(double ratio)
    {
        for (var i = 0; i < _thresholds.Length; i++)
        {
            if (_thresholds[i] > ratio)
            {
                return i;
            }
        }

        return _thresholds.Length;
    }
}
