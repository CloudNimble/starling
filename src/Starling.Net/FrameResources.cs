// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net;

public static class FrameResources
{
    public static string ResolveUrl(string baseUrl, string href)
    {
        // Resolve against the base first: Uri otherwise treats a rooted Unix path as a file URL.
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var bu)
            && Uri.TryCreate(bu, href, out var combined))
        {
            return combined.ToString();
        }

        if (Uri.TryCreate(href, UriKind.Absolute, out var abs))
        {
            return abs.ToString();
        }

        return href;
    }
}
