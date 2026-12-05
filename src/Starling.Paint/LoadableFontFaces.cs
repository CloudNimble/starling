// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using SixLabors.Fonts;

namespace Starling.Paint;

/// <summary>
/// Whether SixLabors.Fonts can read a listed face. A font collection lists a
/// face from its <c>name</c> table and reads the glyph tables on first use, so
/// a face in an outline format it cannot read (macOS PingFang has no
/// <c>loca</c> table) is listed and then throws from shaping. Font matching
/// treats such a face as not installed.
/// </summary>
internal static class LoadableFontFaces
{
    // Keyed by the face's metrics object, not its name, so a broken face never
    // hides a readable face of the same name from another source.
    private static readonly ConditionalWeakTable<FontMetrics, object> s_unloadable = new();

    /// <summary>
    /// Returns <c>false</c> when <paramref name="family"/> has no
    /// <paramref name="style"/> face or that face cannot be read. Reads the
    /// face's tables on the first call for it.
    /// </summary>
    public static bool CanLoad(FontFamily family, FontStyle style)
    {
        return family.TryGetMetrics(style, out var metrics) && CanLoad(metrics);
    }

    /// <summary>
    /// Returns <c>false</c> when the face behind <paramref name="metrics"/>
    /// cannot be read. Reads the face's tables on the first call for it.
    /// </summary>
    public static bool CanLoad(FontMetrics metrics)
    {
        if (s_unloadable.TryGetValue(metrics, out _))
        {
            return false;
        }

        try
        {
            _ = metrics.UnitsPerEm;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            s_unloadable.TryAdd(metrics, ex);
            return false;
        }
    }
}
