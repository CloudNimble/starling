// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.Cascade;

/// <summary>
/// A laid-out size query container (CSS Containment 3 §3). <see cref="Width"/>
/// and <see cref="Height"/> are its content-box size in CSS px; <see cref="Height"/>
/// is null for an <c>inline-size</c> container, which answers only the inline axis.
/// </summary>
public sealed record QueryContainer(double Width, double? Height)
{
    /// <summary>The container's <c>container-name</c> values; empty when it has none.</summary>
    public IReadOnlyList<string> Names { get; init; } = [];
}

/// <summary>
/// A query container size that a computed style read: through a <c>cq*</c> unit
/// or an unnamed query when <see cref="Name"/> is null, else through a query for
/// that container name. An axis is null when no container answered it.
/// </summary>
public readonly record struct ContainerRead(string? Name, double? Width, double? Height);
