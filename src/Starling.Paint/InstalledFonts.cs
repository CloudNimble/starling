// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Collections.Frozen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.Fonts;

namespace Starling.Paint;

/// <summary>
/// The faces of each installed font family: the fonts embedded in
/// <c>Starling.Paint.dll</c>, then the host's system fonts. Every face of a
/// family is listed with the weight, width and slope its OS/2, head and fvar
/// tables declare, so font matching can pick Light, Medium or Black faces as
/// well as Regular and Bold.
/// </summary>
internal static class InstalledFonts
{
    private static readonly Lazy<FrozenDictionary<string, FontFaceHandle[]>> s_embedded = new(LoadEmbedded);
    private static readonly ConcurrentDictionary<string, FontFaceHandle[]> s_system = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lazy<IReadOnlyCollection<FontFamily>?> s_systemFamilies = new(LoadSystemFamilies);

    /// <summary>The family every lookup falls back to last.</summary>
    public const string LastResortFamily = "Open Sans";

    /// <summary>The faces of the installed family <paramref name="name"/>,
    /// or false when no such family is installed.</summary>
    public static bool TryGetFaces(string name, out FontFaceHandle[] faces)
    {
        if (s_embedded.Value.TryGetValue(name, out var embedded))
        {
            faces = embedded;
            return true;
        }

        faces = s_system.GetOrAdd(name, LoadSystemFamily);
        return faces.Length > 0;
    }

    /// <summary>The faces of the first embedded family, for when no named
    /// family resolves.</summary>
    public static FontFaceHandle[] AnyFaces()
    {
        foreach (var faces in s_embedded.Value.Values)
        {
            return faces;
        }

        return [];
    }

    private static FrozenDictionary<string, FontFaceHandle[]> LoadEmbedded()
    {
        var log = NullLoggerFactory.Instance.CreateLogger(typeof(InstalledFonts));
        var byFamily = new Dictionary<string, List<FontFaceHandle>>(StringComparer.OrdinalIgnoreCase);
        var asm = typeof(InstalledFonts).Assembly;
        foreach (var name in asm.GetManifestResourceNames())
        {
            if (!name.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)
                && !name.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var resource = asm.GetManifestResourceStream(name);
            if (resource is null)
            {
                continue;
            }

            try
            {
                var bytes = new byte[resource.Length];
                resource.ReadExactly(bytes);
                using var stream = new MemoryStream(bytes, writable: false);
                new FontCollection().Add(stream, out var description);
                stream.Position = 0;
                var traits = SfntFaces.ReadTraits(stream);
                if (traits.Length == 0)
                {
                    continue;
                }

                if (!byFamily.TryGetValue(description.FontFamilyInvariantCulture, out var faces))
                {
                    faces = [];
                    byFamily[description.FontFamilyInvariantCulture] = faces;
                }

                faces.Add(FontFaceHandle.FromBytes(traits[0], unicodeRange: null, bytes));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                InstalledFontsLog.EmbeddedFontSkipped(log, ex, name);
            }
        }

        return byFamily.ToFrozenDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyCollection<FontFamily>? LoadSystemFamilies()
    {
        try
        {
            return [.. SystemFonts.Families];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // System fonts unavailable (sandbox, unsupported platform, etc.).
            // The embedded fonts still serve as the fallback.
            InstalledFontsLog.SystemFontsUnavailable(NullLoggerFactory.Instance.CreateLogger(typeof(InstalledFonts)), ex);
            return null;
        }
    }

    private static FontFaceHandle[] LoadSystemFamily(string name)
    {
        if (s_systemFamilies.Value is null)
        {
            return [];
        }

        FontFamily family;
        try
        {
            if (!SystemFonts.TryGet(name, out family) || !family.TryGetPaths(out var paths))
            {
                return [];
            }

            var faces = new List<FontFaceHandle>();
            foreach (var path in paths.ToArray().Distinct(StringComparer.Ordinal))
            {
                AddFileFaces(path, family.Name, faces);
            }

            return [.. faces];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return [];
        }
    }

    private static void AddFileFaces(string path, string familyName, List<FontFaceHandle> faces)
    {
        try
        {
            using var file = File.OpenRead(path);
            var traits = SfntFaces.ReadTraits(file);
            if (path.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".otc", StringComparison.OrdinalIgnoreCase))
            {
                // A collection can hold faces of other families.
                var descriptions = FontDescription.LoadFontCollectionDescriptions(path).Span;
                for (var i = 0; i < traits.Length && i < descriptions.Length; i++)
                {
                    if (string.Equals(descriptions[i].FontFamilyInvariantCulture, familyName, StringComparison.OrdinalIgnoreCase))
                    {
                        faces.Add(FontFaceHandle.FromCollectionFile(traits[i], path, i));
                    }
                }

                return;
            }

            if (traits.Length > 0)
            {
                faces.Add(FontFaceHandle.FromFile(traits[0], unicodeRange: null, path));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An unreadable font file adds no face.
        }
    }
}

internal static partial class InstalledFontsLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "skipping malformed embedded font resource '{ResourceName}'")]
    public static partial void EmbeddedFontSkipped(ILogger logger, Exception ex, string resourceName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "system fonts unavailable; bundled fonts will be used as fallback")]
    public static partial void SystemFontsUnavailable(ILogger logger, Exception ex);
}
