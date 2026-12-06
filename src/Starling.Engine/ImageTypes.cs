// SPDX-License-Identifier: Apache-2.0
using Starling.Codecs;

namespace Starling.Engine;

/// <summary>
/// The image types this engine renders: the raster formats
/// <see cref="ImageDecodeSupport"/> reports for this host, plus SVG, which
/// <c>Starling.Paint</c> rasterizes. Image requests, <c>&lt;source type&gt;</c>
/// selection and image documents all ask here, so the engine never
/// advertises a format it cannot decode or rejects one it can.
/// </summary>
internal static class ImageTypes
{
    private const string Svg = "image/svg+xml";

    /// <summary>The <c>Accept</c> header of an image request.</summary>
    public static string Accept { get; } = BuildAccept(ImageDecodeSupport.MimeTypes);

    /// <summary>Whether the engine renders images of <paramref name="mimeType"/>.
    /// Only the essence counts; case, whitespace and parameters are ignored.</summary>
    public static bool IsSupported(ReadOnlySpan<char> mimeType)
    {
        var semicolon = mimeType.IndexOf(';');
        var essence = (semicolon < 0 ? mimeType : mimeType[..semicolon]).Trim(" \t\r\n");
        return essence.Equals(Svg, StringComparison.OrdinalIgnoreCase) || ImageDecodeSupport.CanDecode(essence);
    }

    /// <summary>
    /// [Spec] Fetch §4 fetching: an image request's default <c>Accept</c>
    /// is <c>image/png,image/svg+xml,image/*;q=0.8,*/*;q=0.5</c>. AVIF and
    /// WebP lead it when <paramref name="rasterTypes"/> holds them, as in
    /// Chrome and Firefox, because servers send them only when named. A
    /// format the host cannot decode is never named.
    /// </summary>
    internal static string BuildAccept(IReadOnlyList<string> rasterTypes)
    {
        var named = new List<string>(5);
        foreach (var type in (ReadOnlySpan<string>)["image/avif", "image/webp", "image/png"])
        {
            if (rasterTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
            {
                named.Add(type);
            }
        }

        named.Add(Svg);
        named.Add("image/*;q=0.8");
        named.Add("*/*;q=0.5");
        return string.Join(',', named);
    }
}
