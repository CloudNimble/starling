// SPDX-License-Identifier: Apache-2.0
using Starling.Css.FontLoading;
using Starling.Dom;
using Starling.Paint;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Engine;

/// <summary>
/// Loads the CSS-connected faces that page text uses after the load-time
/// font fetch: faces of <c>@font-face</c> rules that script added.
/// </summary>
internal sealed class UsedFontFaceLoads(
    FontFaceFetcher fetcher, FontFaceRegistry registry, Document document, StarlingUrl baseUrl, BoxLayoutHost layout)
{
    /// <summary>Lays the page out when an unloaded connected face exists,
    /// then loads the ones its text asked for.</summary>
    /// <returns>True when a load ran, so script has promises and events to
    /// settle and layout must run again.</returns>
    public async Task<bool> LoadAsync(CancellationToken ct)
    {
        var anyUnloaded = false;
        foreach (var face in document.Fonts.Entries)
        {
            if (face.IsCssConnected && face.Status == FontFaceLoadStatus.Unloaded)
            {
                anyUnloaded = true;
                break;
            }
        }

        if (!anyUnloaded)
        {
            return false;
        }

        layout.EnsureLaidOut();
        return await fetcher.LoadRequestedFacesAsync(document, registry, baseUrl, ct).ConfigureAwait(false);
    }
}
