// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Net.Fetch;

namespace Starling.Engine;

/// <summary>The element side of <see cref="Starling.Net.GuardedFetch"/>, which
/// fetches a document's style sheets, scripts and fonts.</summary>
internal static class SubresourceFetch
{
    /// <summary>The state of an element's <c>crossorigin</c> attribute.</summary>
    public static CorsSettings ModeOf(Element element) => CorsSettingsAttribute.Parse(element.GetAttribute("crossorigin"));
}
