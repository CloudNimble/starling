// SPDX-License-Identifier: Apache-2.0
using Starling.Bindings;
using Starling.Dom;

namespace Starling.Js.Hosting;

public sealed class WindowViewport(double width, double height, Func<ILayoutHost?> layoutHost)
{
    public double Width { get; } = width;
    public double Height { get; } = height;
    public string Orientation => Width >= Height ? "landscape-primary" : "portrait-primary";
    public double ScrollX => layoutHost()?.GetRootScrollMetrics().ScrollLeft ?? 0;
    public double ScrollY => layoutHost()?.GetRootScrollMetrics().ScrollTop ?? 0;
    public MediaQueryResult MatchMedia(string query) => new(query, layoutHost()?.MatchMedia(query) ?? false);
    public WindowComputedStyle GetComputedStyle(Element element) => new(layoutHost(), element);
}

public sealed record MediaQueryResult(string Media, bool Matches);

public sealed class WindowComputedStyle(ILayoutHost? layoutHost, Element element)
{
    public string GetPropertyValue(string property) => property.Length == 0 ? "" : layoutHost?.GetComputedProperty(element, property) ?? "";
}
