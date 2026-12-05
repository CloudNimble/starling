// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Geometry;
using Starling.Dom;

namespace Starling.Bindings;

/// <summary>Intersection Observer §2.4 <c>IntersectionObserverEntry</c>.</summary>
internal sealed class IntersectionObserverEntry
{
    /// <summary>Milliseconds since the time origin.</summary>
    public required double Time { get; init; }

    /// <summary>Null when the root is not the implicit root of the target's
    /// document.</summary>
    public required DomRectReadOnly? RootBounds { get; init; }

    public required DomRectReadOnly BoundingClientRect { get; init; }

    public required DomRectReadOnly IntersectionRect { get; init; }

    public required bool IsIntersecting { get; init; }

    public required bool IsVisible { get; init; }

    public required double IntersectionRatio { get; init; }

    public required Element Target { get; init; }
}
