using System.Collections.Frozen;
using System.Globalization;
using SixLabors.Fonts;
using SixLabors.Fonts.WellKnownIds;
using Starling.Css.FontFace;

namespace Starling.Paint;

/// <summary>
/// Per-document registry of <c>@font-face</c>-declared typefaces. The
/// <c>FontFaceFetcher</c> in <c>Starling.Engine</c> populates this once
/// stylesheets have landed and their <c>url()</c> sources are fetched and
/// loaded.
/// <para>
/// The engine paints through ImageSharp.Drawing, which owns its own
/// font collection. <see cref="ImageSharpFontLookup.LoadCollection(FontFaceRegistry?)"/>
/// snapshots this registry at backend construction time, so any face
/// registered before <c>Painter.RenderDocument</c> participates in
/// font-family resolution alongside the bundled and system fonts.
/// </para>
/// </summary>
/// <remarks>
/// Lookup is case-insensitive on the family name to match CSS family matching
/// (family names compare ASCII case-insensitively per CSS Fonts 3 §5.1), and
/// quote/whitespace-insensitive via <see cref="FontFamilyKey.Normalize"/> so a
/// face registered as <c>'TwitterChirp'</c> is found by <c>TwitterChirp</c>
/// and vice versa.
/// </remarks>
public sealed class FontFaceRegistry : IDisposable
{
    private readonly Dictionary<string, List<RegisteredFace>> _byFamily =
        new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    /// <summary>Bumps on every successful registration. Lets consumers that
    /// snapshot the registry (the cached text measurer, the paint backend's
    /// font collection) detect a new @font-face without re-parsing fonts on
    /// every use.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Loads <paramref name="fontBytes"/> as a face and registers it for
    /// <paramref name="family"/>. <paramref name="unicodeRange"/> (optional)
    /// restricts which codepoints the face applies to; when null the face
    /// covers everything. Returns <c>false</c> if the font cannot be decoded;
    /// fail-soft to match the stylesheet/image fetchers.
    /// </summary>
    public bool TryAdd(
        string family,
        bool bold,
        bool italic,
        ReadOnlySpan<byte> fontBytes,
        UnicodeRangeSet? unicodeRange = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(family);
        // Key on the canonical family name: surrounding quotes/whitespace are
        // CSS syntax, not part of the name, and must not split the key space.
        family = FontFamilyKey.Normalize(family);
        if (family.Length == 0)
        {
            return false;
        }

        if (fontBytes.Length == 0)
        {
            return false;
        }

        byte[] bytes;
        try
        {
            // Registration is the boundary where bad src entries must fail so
            // CSS Fonts fallback can continue to the next source.
            bytes = Woff2Decoder.IsWoff2(fontBytes) ? Woff2Decoder.Decode(fontBytes) : fontBytes.ToArray();
            using var stream = new MemoryStream(bytes, writable: false);
            var loaded = new FontCollection().Add(stream);

            // Add reads only the name table. Force the glyph tables to load
            // here, or a font SixLabors cannot decode throws later, from
            // layout, where nothing can fall back to the next source.
            foreach (var style in loaded.GetAvailableStyles().Span)
            {
                if (!loaded.TryGetMetrics(style, out var metrics))
                {
                    return false;
                }

                _ = metrics.UnitsPerEm;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }

        Register(family, new RegisteredFace(bold, italic, unicodeRange, new FetchedFont(bytes)));
        return true;
    }

    /// <summary>
    /// Registers the installed font face that <c>local(<paramref name="faceName"/>)</c>
    /// names for <paramref name="family"/>. Per CSS Fonts 4 §4.3.3.1 the name
    /// matches one face by its full font name or PostScript name, never a
    /// family. Returns <c>false</c> when no installed face has that name.
    /// Faces inside font collection files (<c>.ttc</c>, <c>.otc</c>) are not
    /// matched.
    /// </summary>
    public bool TryAddLocal(
        string family,
        bool bold,
        bool italic,
        string faceName,
        UnicodeRangeSet? unicodeRange)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(family);
        family = FontFamilyKey.Normalize(family);
        if (family.Length == 0 || !s_installedFaces.Value.TryGetValue(faceName.Trim(), out var path))
        {
            return false;
        }

        Register(family, new RegisteredFace(bold, italic, unicodeRange, new InstalledFont(path)));
        return true;
    }

    private void Register(string family, RegisteredFace face)
    {
        if (!_byFamily.TryGetValue(family, out var faces))
        {
            faces = [];
            _byFamily[family] = faces;
        }

        faces.Add(face);
        Version++;
    }

    // Full font name and PostScript name of each installed single-face font
    // file, mapped to its path. Built on the first local() lookup.
    private static readonly Lazy<FrozenDictionary<string, string>> s_installedFaces = new(IndexInstalledFaces);

    private static FrozenDictionary<string, string> IndexInstalledFaces()
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var family in SystemFonts.Families)
            {
                if (!family.TryGetPaths(out var paths))
                {
                    continue;
                }

                foreach (var path in paths.Span)
                {
                    IndexInstalledFace(path, byName);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // No readable system fonts: every local() lookup misses.
        }

        return byName.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static void IndexInstalledFace(string path, Dictionary<string, string> byName)
    {
        if (path.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".otc", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            var description = FontDescription.LoadDescription(path);
            byName.TryAdd(description.FontNameInvariantCulture, path);
            byName.TryAdd(description.GetNameById(CultureInfo.InvariantCulture, KnownNameIds.PostscriptName), path);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An unreadable font file is not a local() candidate.
        }
    }

    /// <summary>
    /// Adds every registered face to <paramref name="collection"/> and returns
    /// an alias map from each declared <c>@font-face</c> <c>font-family</c> to
    /// the <see cref="FontFamily"/> handles SixLabors created for it. Used by
    /// the paint backend (<see cref="ImageSharpFontLookup.LoadCollection(FontFaceRegistry?)"/>)
    /// to fold web fonts into the per-render <c>FontCollection</c> snapshot.
    /// <para>
    /// SixLabors.Fonts names each family from the font's own <c>name</c> table
    /// on <c>FontCollection.Add</c>, ignoring the declared family. Google Fonts'
    /// per-weight instances mangle that name (the 500-weight Inter Tight file
    /// reports "Inter Tight Medium", the 600 reports "Inter Tight SemiBold"), so
    /// the collection can't be looked up by the name the CSS uses. The returned
    /// alias map restores the CSS contract: the declared family resolves to the
    /// faces registered for it, whatever the font files call themselves.
    /// </para>
    /// </summary>
    internal IReadOnlyDictionary<string, IReadOnlyList<FontFamily>> AddTo(FontCollection collection)
    {
        var aliases = new Dictionary<string, IReadOnlyList<FontFamily>>(StringComparer.OrdinalIgnoreCase);
        if (_disposed)
        {
            return aliases;
        }

        foreach (var (declaredFamily, faces) in _byFamily)
        {
            List<FontFamily>? loaded = null;
            foreach (var face in SelectRepresentativeFaces(faces))
            {
                switch (face.Data)
                {
                    case InstalledFont installed:
                        // A local() face is one face. Loading it into its own
                        // collection keeps the alias from also reaching the
                        // other styles of the installed family.
                        (loaded ??= []).Add(new FontCollection().Add(installed.Path));
                        break;
                    case FetchedFont fetched:
                        using (var stream = new MemoryStream(fetched.Bytes, writable: false))
                        {
                            (loaded ??= []).Add(collection.Add(stream));
                        }

                        break;
                }
            }
            if (loaded is { Count: > 0 })
            {
                aliases[declaredFamily] = loaded;
            }
        }
        return aliases;
    }

    // SixLabors' FontCollection keys faces by the font's own (family, style)
    // name from its `name` table and has no unicode-range awareness: adding
    // several same-named subset faces — exactly what Google Fonts' unicode-range
    // splitting produces (one @font-face per script: latin, latin-ext, cyrillic,
    // greek, …) — leaves a later resolve picking an arbitrary subset, frequently
    // a non-Latin one that lacks ASCII glyphs, so ordinary text rasterises as
    // .notdef tofu. Fold in at most one face per (bold, italic): the one whose
    // unicode-range covers Basic Latin (or that carries no range at all), so a
    // registered family always resolves to a face that actually holds its glyphs.
    // A (bold, italic) bucket containing only non-Latin subsets is dropped, which
    // lets the cascade's font-family fallback take over (e.g. → monospace) rather
    // than rendering tofu. Non-Latin codepoints fall back through the system font
    // stack the same way.
    private static IEnumerable<RegisteredFace> SelectRepresentativeFaces(List<RegisteredFace> faces)
    {
        // 'A' (U+0041) is a stable Basic-Latin probe: Google's "latin" subset
        // (U+0000–00FF) covers it; every other script subset excludes it.
        const int LatinProbe = 'A';

        foreach (var group in faces.GroupBy(f => (f.Bold, f.Italic)))
        {
            RegisteredFace? unrestricted = null;
            RegisteredFace? latin = null;
            foreach (var f in group)
            {
                if (f.UnicodeRange is null) { unrestricted = f; break; }
                if (latin is null && f.UnicodeRange.Contains(LatinProbe))
                {
                    latin = f;
                }
            }

            if ((unrestricted ?? latin) is { } pick)
            {
                yield return pick;
            }
        }
    }

    /// <summary>
    /// Returns the registered font bytes for the given family / weight / style,
    /// honouring <c>unicode-range</c> when <paramref name="probeCodepoint"/>
    /// is provided. Exact bold/italic match wins; otherwise the first
    /// covering face wins. A face registered from <c>local()</c> has no bytes
    /// and is not returned. Used by tests that exercise the registry directly;
    /// the paint backend consumes the registry via
    /// <see cref="AddTo"/>.
    /// </summary>
    internal bool TryGet(string family, bool bold, bool italic, int? probeCodepoint, out byte[] fontBytes)
    {
        if (_disposed || !_byFamily.TryGetValue(FontFamilyKey.Normalize(family), out var faces) || faces.Count == 0)
        {
            fontBytes = [];
            return false;
        }

        byte[]? firstCovering = null;
        foreach (var f in faces)
        {
            if (f.Data is not FetchedFont { Bytes: var bytes }
                || (probeCodepoint is int cp && f.UnicodeRange is { } range && !range.Contains(cp)))
            {
                continue;
            }

            firstCovering ??= bytes;
            if (f.Bold == bold && f.Italic == italic)
            {
                fontBytes = bytes;
                return true;
            }
        }

        if (firstCovering is not null)
        {
            fontBytes = firstCovering;
            return true;
        }

        fontBytes = [];
        return false;
    }

    /// <summary>
    /// Disposes the registry; subsequent registrations throw and no registered
    /// faces are exposed to paint backends.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _byFamily.Clear();
    }

    private abstract record FaceData;

    /// <summary>The bytes of a fetched <c>url()</c> source.</summary>
    private sealed record FetchedFont(byte[] Bytes) : FaceData;

    /// <summary>The file of the installed face a <c>local()</c> source matched.</summary>
    private sealed record InstalledFont(string Path) : FaceData;

    private readonly record struct RegisteredFace(
        bool Bold,
        bool Italic,
        UnicodeRangeSet? UnicodeRange,
        FaceData Data);
}
