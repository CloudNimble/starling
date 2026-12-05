using AwesomeAssertions;
using SixLabors.Fonts;
using SixLabors.ImageSharp.Drawing.Text;
using Starling.Css.FontFace;
using Starling.Layout.Text;
using Starling.Spec;
namespace Starling.Paint.Tests;

/// <summary>
/// Locks down the regression where the ImageSharp backend held only the
/// bundled OpenSans-Regular in its <see cref="FontCollection"/>, so
/// <c>font-family: "Helvetica Neue", Helvetica, Arial, sans-serif</c> resolved
/// to OpenSans Regular even on Bold/Italic requests. <see cref="ImageSharpFontLookup"/>
/// now loads system fonts and expands CSS generics so Bold/Italic faces
/// resolve to real fonts on macOS (and other supported platforms).
/// </summary>
[TestClass]
public sealed class ImageSharpFontLookupTests
{
    private const float Size = 16f;

    /// <summary>Bundled OpenSans-Regular guarantees the collection is never empty.</summary>
    [TestMethod]
    public void Collection_loads_at_least_the_bundled_family()
    {
        var collection = ImageSharpFontLookup.LoadCollection();
        var families = collection.Families.ToList();
        families.Should().NotBeEmpty(
            "the bundled OpenSans-Regular.ttf is embedded in Starling.Paint.dll and is the final fallback");
        families.Should().Contain(f => f.Name.Contains("Open Sans", StringComparison.OrdinalIgnoreCase),
            "OpenSans is the deterministic fallback face the engine ships with");
    }

    /// <summary>
    /// Skip on platforms where the host has no installed sans-serif (sandboxed
    /// CI without any system fonts). The probe consults
    /// <see cref="SystemFonts"/> directly so a regression that prevents the
    /// lookup from consulting system fonts fails the test rather than
    /// skipping it.
    /// </summary>
    [TestMethod]
    public void Generic_sans_serif_resolves_to_a_system_family_when_available()
    {
        if (!(HostHasInstalledSansSerif())) { Assert.Inconclusive("no major system sans-serif installed on this host; nothing to assert"); return; }

        var collection = ImageSharpFontLookup.LoadCollection();
        var spec = new FontSpec(["sans-serif"], bold: false, italic: false);
        var font = ImageSharpFontLookup.CreateFont(collection, spec, Size);

        // sans-serif must expand to a non-OpenSans system family when one is
        // present. Resolving to OpenSans on a host that has Helvetica/Arial
        // is the regression this test guards against.
        font.Family.Name.Should().NotContain("Open Sans",
            "sans-serif should expand to a system family on a host that has one — the regression collapsed it back to bundled OpenSans");
    }

    /// <summary>
    /// The regression: h1 elements rendered as OpenSans Regular because no
    /// Bold face was registered. Verifies that a Bold request lands on a
    /// real Bold face (whichever family resolves on this host).
    /// </summary>
    [TestMethod]
    public void Bold_request_resolves_to_a_bold_face_when_one_exists()
    {
        if (!(HostHasInstalledFontStyle(FontStyle.Bold))) { Assert.Inconclusive("no system family with a Bold face on this host; can't verify Bold selection"); return; }

        var collection = ImageSharpFontLookup.LoadCollection();
        var spec = new FontSpec(["sans-serif"], bold: true, italic: false);
        var font = ImageSharpFontLookup.CreateFont(collection, spec, Size);

        font.IsBold.Should().BeTrue(
            "a CSS Bold spec must round-trip to a real Bold face — synthesised bold doesn't fix the regression");
    }

    /// <summary>
    /// Some system families also carry width variants of a style. macOS
    /// HelveticaNeue.ttc files "Condensed Bold" under the "Helvetica Neue"
    /// family as a second Bold face, and SixLabors.Fonts may return it for a
    /// Bold request. With <c>font-stretch: normal</c>, a Bold request must land
    /// on the normal-width Bold face.
    /// </summary>
    [TestMethod]
    [Spec("css-fonts-4", "https://www.w3.org/TR/css-fonts-4/#font-style-matching", section: "5.2")]
    public void Bold_request_skips_width_variant_faces_in_the_same_family()
    {
        var families = SystemFamiliesWithNormalAndWidthVariantBold();
        if (families.Count == 0) { Assert.Inconclusive("no system family with both a normal and a width-variant Bold face on this host"); return; }

        var collection = ImageSharpFontLookup.LoadCollection();
        foreach (var family in families)
        {
            var font = ImageSharpFontLookup.CreateFont(collection, new FontSpec([family], bold: true, italic: false), Size);

            font.FontMetrics.Description.FontSubFamilyNameInvariantCulture.Should().Be("Bold",
                $"a Bold request for {family} must resolve to its normal-width Bold face, not {font.FontMetrics.Description.FontNameInvariantCulture}");
        }
    }

    /// <summary>Same regression, italic variant.</summary>
    [TestMethod]
    public void Italic_request_resolves_to_an_italic_face_when_one_exists()
    {
        if (!(HostHasInstalledFontStyle(FontStyle.Italic))) { Assert.Inconclusive("no system family with an Italic face on this host; can't verify Italic selection"); return; }

        var collection = ImageSharpFontLookup.LoadCollection();
        var spec = new FontSpec(["sans-serif"], bold: false, italic: true);
        var font = ImageSharpFontLookup.CreateFont(collection, spec, Size);

        font.IsItalic.Should().BeTrue(
            "a CSS Italic spec must round-trip to a real Italic face");
    }

    /// <summary>
    /// Unknown family names are expected to fall through to the bundled
    /// OpenSans rather than throwing — keeps obscure or platform-specific
    /// families from blowing up the renderer.
    /// </summary>
    [TestMethod]
    public void Unknown_family_falls_back_to_bundled_open_sans()
    {
        var collection = ImageSharpFontLookup.LoadCollection();
        var spec = new FontSpec(["This Family Definitely Does Not Exist 12345"], bold: false, italic: false);

        var font = ImageSharpFontLookup.CreateFont(collection, spec, Size);

        font.Family.Name.Should().Contain("Open Sans",
            "the bundled OpenSans is the documented terminal fallback");
    }

    /// <summary>
    /// Two specs that differ only in <see cref="FontSpec.Bold"/> must produce
    /// fonts with different advance widths — proof that the lookup is
    /// actually pulling a different face, not synthesising weight via stroke
    /// width. This is the failure mode the regression bisects on: without the
    /// fix, both renders measured to the same width because both resolved to
    /// OpenSans Regular.
    /// </summary>
    [TestMethod]
    public void Bold_and_regular_measure_different_widths()
    {
        if (!(HostHasInstalledFontStyle(FontStyle.Bold))) { Assert.Inconclusive("no system Bold face on this host; can't compare Regular vs Bold metrics"); return; }

        var collection = ImageSharpFontLookup.LoadCollection();
        var regularSpec = new FontSpec(["sans-serif"], bold: false, italic: false);
        var boldSpec = new FontSpec(["sans-serif"], bold: true, italic: false);

        const string Probe = "The quick brown fox jumps over the lazy dog";
        var regularFont = ImageSharpFontLookup.CreateFont(collection, regularSpec, Size);
        var boldFont = ImageSharpFontLookup.CreateFont(collection, boldSpec, Size);

        var regularWidth = TextMeasurer.MeasureAdvance(Probe, new TextOptions(regularFont)).Width;
        var boldWidth = TextMeasurer.MeasureAdvance(Probe, new TextOptions(boldFont)).Width;

        boldWidth.Should().NotBe(regularWidth,
            "bold and regular faces must produce different advance widths; identical means we fell back to the same Regular face");
    }

    /// <summary>
    /// Probes the host's installed font collection directly (independent of
    /// <see cref="ImageSharpFontLookup"/>), so a regression that ignores
    /// system fonts fails the dependent test rather than skipping it.
    /// </summary>
    private static bool HostHasInstalledSansSerif()
    {
        try
        {
            var sys = SystemFonts.Collection;
            return sys.TryGet("Helvetica Neue", out _)
                || sys.TryGet("Helvetica", out _)
                || sys.TryGet("Arial", out _)
                || sys.TryGet("Segoe UI", out _)
                || sys.TryGet("DejaVu Sans", out _)
                || sys.TryGet("Liberation Sans", out _)
                || sys.TryGet("Inter", out _);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static List<string> SystemFamiliesWithNormalAndWidthVariantBold()
    {
        var found = new List<string>();
        try
        {
            foreach (var family in SystemFonts.Families)
            {
                if (!family.TryGetPaths(out var paths))
                {
                    continue;
                }

                bool normal = false;
                bool variant = false;
                foreach (var path in paths.ToArray().Distinct(StringComparer.Ordinal))
                {
                    var faces = path.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)
                        ? FontDescription.LoadFontCollectionDescriptions(path).ToArray()
                        : [FontDescription.LoadDescription(path)];
                    foreach (var face in faces)
                    {
                        if (face.Style != FontStyle.Bold || face.FontFamilyInvariantCulture != family.Name)
                        {
                            continue;
                        }

                        var sub = face.FontSubFamilyNameInvariantCulture;
                        normal |= sub == "Bold";
                        variant |= sub.Contains("Condensed", StringComparison.OrdinalIgnoreCase)
                            || sub.Contains("Narrow", StringComparison.OrdinalIgnoreCase);
                    }
                }

                if (normal && variant)
                {
                    found.Add(family.Name);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // System fonts unavailable on this host.
        }

        return found;
    }

    private static bool HostHasInstalledFontStyle(FontStyle style)
    {
        try
        {
            foreach (var family in SystemFonts.Collection.Families)
            {
                var styles = family.GetAvailableStyles().Span;
                for (var i = 0; i < styles.Length; i++)
                {
                    if (styles[i] == style)
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // System fonts unavailable on this host.
        }
        return false;
    }
    /// <summary>
    /// Locks down the <c>FontFaceRegistry</c> → <c>FontCollection</c> wiring:
    /// font bytes registered through the per-document registry must appear in
    /// the collection returned by <see cref="ImageSharpFontLookup.LoadCollection(FontFaceRegistry?)"/>.
    /// Re-uses the bundled OpenSans bytes as a known-good font — the
    /// assertion is on the registry round-trip, not on which family ends up
    /// in the collection (that depends on what the font's own name table
    /// reports, which SixLabors.Fonts uses verbatim during
    /// <c>FontCollection.Add</c>).
    /// </summary>
    [TestMethod]
    public void Registered_web_font_bytes_appear_in_loaded_collection()
    {
        var asm = typeof(ImageSharpFontLookup).Assembly;
        var fontResource = asm.GetManifestResourceNames()
            .First(n => n.EndsWith("OpenSans-Regular.ttf", StringComparison.OrdinalIgnoreCase));
        using var stream = asm.GetManifestResourceStream(fontResource)!;
        var fontBytes = new byte[stream.Length];
        stream.ReadExactly(fontBytes);

        using var registry = new FontFaceRegistry();
        registry.TryAdd("WebProbe", bold: false, italic: false, fontBytes).Should().BeTrue(
            "the bundled OpenSans is valid font data and should register cleanly");

        var collection = ImageSharpFontLookup.LoadCollection(registry);
        collection.TryGet("Open Sans", out _).Should().BeTrue(
            "the registry-fed font identifies itself as 'Open Sans' via its name table, so LoadCollection must surface it");
    }

    /// <summary>
    /// Regression (netclaw.dev terminal rendered as .notdef tofu): Google Fonts
    /// splits a family into one <c>@font-face</c> per script subset, each with a
    /// <c>unicode-range</c> but the same internal family name. SixLabors' font
    /// collection is name-keyed and unicode-range-blind, so folding in a subset
    /// that can't serve Basic Latin lets it shadow the Latin face and ASCII text
    /// rasterises as tofu. <see cref="FontFaceRegistry.AddTo"/> must drop such a
    /// face so the cascade's font-family fallback (e.g. → <c>monospace</c>) takes
    /// over instead. (Bytes here are full OpenSans; the registry's
    /// <c>unicode-range</c> metadata — straight from the CSS — is what marks the
    /// face as a non-Latin subset.)
    /// </summary>
    [TestMethod]
    public void AddTo_drops_webfont_subset_that_excludes_basic_latin()
    {
        var bytes = BundledOpenSansBytes();
        using var registry = new FontFaceRegistry();
        var cyrillicOnly = new UnicodeRangeSet([(0x0400, 0x04FF)]);
        registry.TryAdd("Probe", bold: false, italic: false, bytes, cyrillicOnly)
            .Should().BeTrue("the bytes are valid OpenSans; the subset face registers");

        var collection = new FontCollection();
        registry.AddTo(collection);

        collection.Families.Should().BeEmpty(
            "a subset face that can't serve Basic Latin must not be folded into the paint collection — otherwise it shadows the Latin face and ASCII renders as tofu");
    }

    /// <summary>
    /// The complement of <see cref="AddTo_drops_webfont_subset_that_excludes_basic_latin"/>:
    /// the Latin-covering subset is the representative face and must be folded in.
    /// </summary>
    [TestMethod]
    public void AddTo_keeps_webfont_subset_that_covers_basic_latin()
    {
        var bytes = BundledOpenSansBytes();
        using var registry = new FontFaceRegistry();
        var latin = new UnicodeRangeSet([(0x0000, 0x00FF)]);
        registry.TryAdd("Probe", bold: false, italic: false, bytes, latin).Should().BeTrue();

        var collection = new FontCollection();
        registry.AddTo(collection);

        collection.Families.Should().Contain(
            f => f.Name.Contains("Open Sans", StringComparison.OrdinalIgnoreCase),
            "the Latin-covering subset must be folded in so ASCII text resolves to a real face");
    }

    /// <summary>
    /// Mirrors Google Fonts' document order — non-Latin subsets first, the Latin
    /// subset last. The Latin representative must still win regardless of order,
    /// and ASCII must shape to real glyphs (not .notdef).
    /// </summary>
    [TestMethod]
    public void AddTo_prefers_latin_face_when_a_non_latin_subset_is_registered_first()
    {
        var bytes = BundledOpenSansBytes();
        using var registry = new FontFaceRegistry();
        registry.TryAdd("Probe", false, false, bytes, new UnicodeRangeSet([(0x0400, 0x04FF)]));
        registry.TryAdd("Probe", false, false, bytes, new UnicodeRangeSet([(0x0000, 0x00FF)]));

        var collection = new FontCollection();
        registry.AddTo(collection);

        collection.Families.Should().Contain(
            f => f.Name.Contains("Open Sans", StringComparison.OrdinalIgnoreCase));
        var font = ImageSharpFontLookup.CreateFont(collection, new FontSpec(["Open Sans"], false, false), Size);
        TextMeasurer.MeasureAdvance("netclaw init", new TextOptions(font)).Width
            .Should().BeGreaterThan(0, "ASCII must shape to real glyphs once the Latin face is the representative");
    }

    /// <summary>
    /// A family the font library lists but cannot load is unavailable, so
    /// matching moves on to the next family. The broken family is Open Sans
    /// with its <c>loca</c> table directory entry renamed; the collection
    /// lists it by name and the face throws only when its tables load.
    /// </summary>
    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-style-matching")]
    public void Family_whose_face_cannot_load_is_skipped_for_the_next_family()
    {
        var collection = new FontCollection();
        using (var broken = new MemoryStream(BundledOpenSansWithRenamedTable("loca"u8)))
        {
            collection.Add(broken);
        }

        using (var geist = new MemoryStream(BundledFontBytes("Geist-Variable.ttf")))
        {
            collection.Add(geist);
        }

        FontSpec[] specs =
        [
            new(["Open Sans", "Geist"], bold: false, italic: false),
            new(["Open Sans", "Geist"], Bold: false, Italic: false, [new Starling.Layout.Text.FontVariation("wght", 700)]),
        ];
        foreach (var spec in specs)
        {
            var font = ImageSharpFontLookup.CreateFont(collection, spec, Size);

            font.Family.Name.Should().Be("Geist");
            TextMeasurer.MeasureAdvance("Hello", ImageSharpFontLookup.BaselineTextOptions(font)).Width
                .Should().BeGreaterThan(0);
        }
    }

    /// <summary>
    /// macOS lists PingFang SC, but SixLabors.Fonts 3.2.1 cannot load
    /// <c>PingFangUI.ttc</c>. Text that names it measures as the next family.
    /// </summary>
    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-style-matching")]
    public void Installed_family_that_cannot_load_measures_as_the_next_family()
    {
        if (!InstalledFamilyFailsToLoad("PingFang SC")) { Assert.Inconclusive("PingFang SC is not installed, or it loads on this host"); return; }

        using var measurer = new ImageSharpTextMeasurer();
        const string Text = "你好，世界 Hello";

        measurer.MeasureWidth(Text, Size, new FontSpec(["PingFang SC", "Geist"], bold: false, italic: false))
            .Should().Be(measurer.MeasureWidth(Text, Size, new FontSpec(["Geist"], bold: false, italic: false)));
    }

    internal static bool InstalledFamilyFailsToLoad(string name)
    {
        try
        {
            if (!SystemFonts.TryGet(name, out var family))
            {
                return false;
            }

            _ = family.CreateFont(Size, family.GetAvailableStyles().Span[0]).FontMetrics.UnitsPerEm;
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return true;
        }
    }

    private static byte[] BundledOpenSansWithRenamedTable(ReadOnlySpan<byte> table)
    {
        var bytes = BundledOpenSansBytes();
        var tableCount = (bytes[4] << 8) | bytes[5];
        for (var i = 0; i < tableCount; i++)
        {
            var tag = bytes.AsSpan(12 + (16 * i), 4);
            if (tag.SequenceEqual(table))
            {
                "zzzz"u8.CopyTo(tag);
            }
        }

        return bytes;
    }

    private static byte[] BundledOpenSansBytes() => BundledFontBytes("OpenSans-Regular.ttf");

    private static byte[] BundledFontBytes(string fileName)
    {
        var asm = typeof(ImageSharpFontLookup).Assembly;
        var res = asm.GetManifestResourceNames()
            .First(n => n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase));
        using var stream = asm.GetManifestResourceStream(res)!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>
    /// Invalid downloaded font data must fail during registration so the
    /// <c>@font-face</c> loader can keep trying later <c>src</c> entries.
    /// </summary>
    [TestMethod]
    public void Registry_rejects_unreadable_font_bytes()
    {
        using var registry = new FontFaceRegistry();

        registry.TryAdd("BrokenWebFont", bold: false, italic: false, [0x77, 0x4F, 0x46, 0x46])
            .Should().BeFalse("unreadable font data must not claim a CSS src slot");
    }

    /// <summary>
    /// <c>FontCollection.Add</c> reads only the name table, so a font whose
    /// glyph tables cannot be read registers and then throws from layout. It
    /// must fail at registration, where the loader can still try the next
    /// <c>src</c> entry. The bytes are Open Sans with its <c>glyf</c> table
    /// directory entry renamed.
    /// </summary>
    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#src-desc")]
    public void Registry_rejects_font_whose_glyph_tables_cannot_be_read()
    {
        var bytes = BundledOpenSansWithRenamedTable("glyf"u8);

        using var registry = new FontFaceRegistry();

        registry.TryAdd("BrokenWebFont", bold: false, italic: false, bytes)
            .Should().BeFalse("a font with no readable glyph table must not claim a CSS src slot");
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-style-matching")]
    public void Variable_font_is_measured_at_the_requested_weight()
    {
        using var measurer = new ImageSharpTextMeasurer();

        var light = measurer.MeasureWidth(StemText, Size, GeistAtWeight(200));
        var black = measurer.MeasureWidth(StemText, Size, GeistAtWeight(900));

        black.Should().BeGreaterThan(light, "the bundled Geist has a wght axis from 100 to 900");
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-optical-sizing-def")]
    public void Opsz_variation_leaves_a_font_without_the_axis_unchanged()
    {
        using var measurer = new ImageSharpTextMeasurer();
        var withOpsz = new FontSpec(
            ["Geist"],
            Bold: false,
            Italic: false,
            [new Starling.Layout.Text.FontVariation("opsz", 48), new Starling.Layout.Text.FontVariation("wght", 400)]);

        measurer.MeasureWidth(StemText, Size, withOpsz)
            .Should().Be(measurer.MeasureWidth(StemText, Size, GeistAtWeight(400)), "the bundled Geist has only a wght axis");
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-style-matching")]
    public void Weight_outside_the_axis_range_is_clamped_to_the_range()
    {
        using var measurer = new ImageSharpTextMeasurer();

        measurer.MeasureWidth(StemText, Size, GeistAtWeight(1000))
            .Should().Be(measurer.MeasureWidth(StemText, Size, GeistAtWeight(900)));
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#local-font-fallback")]
    public void Local_source_resolves_an_installed_face_by_full_name_and_by_postscript_name()
    {
        if (FirstInstalledFace() is not { } installed) { Assert.Inconclusive("no installed single-face font file on this host"); return; }

        foreach (var faceName in new[] { installed.FullName, installed.PostScriptName, installed.FullName.ToUpperInvariant() })
        {
            using var registry = new FontFaceRegistry();
            registry.TryAddLocal("Alias", bold: false, italic: false, faceName, unicodeRange: null)
                .Should().BeTrue($"'{faceName}' names an installed face");

            var collection = ImageSharpFontLookup.LoadCollection(registry);
            var font = ImageSharpFontLookup.CreateFont(collection, new FontSpec(["Alias"], bold: false, italic: false), Size);

            font.FontMetrics.Description.FontNameInvariantCulture.Should().Be(installed.FullName);
        }
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#local-font-fallback")]
    public void Local_source_that_names_no_installed_face_is_not_registered()
    {
        using var registry = new FontFaceRegistry();

        registry.TryAddLocal("Alias", bold: false, italic: false, "Starling No Such Face 7f3a", unicodeRange: null)
            .Should().BeFalse();
        registry.Version.Should().Be(0);
    }

    /// <summary>
    /// A composite glyph is drawn from its components at the requested
    /// instance, so its contours cover the area of its components' contours at
    /// that instance. Glyph IDs are from the bundled Geist: i (292) is dotlessi
    /// (293) and uni0307 (914); Eogonek (51) is E (36) and uni0328 (932).
    /// </summary>
    [PendingFact("SixLabors.Fonts 3.2.1 assembles composites from the default outlines of their components; fixed upstream in SixLabors/Fonts#576, not yet released")]
    [Spec("opentype-gvar", "https://learn.microsoft.com/en-us/typography/opentype/spec/gvar", "#point-numbers-and-processing-for-composite-glyphs")]
    [DataRow(100f, 292, 293, 914)]
    [DataRow(900f, 292, 293, 914)]
    [DataRow(900f, 51, 36, 932)]
    public void Composite_glyph_follows_the_weight_axis_of_its_components(float weight, int composite, int first, int second)
    {
        var font = ImageSharpFontLookup.CreateFont(ImageSharpFontLookup.LoadCollection(), GeistAtWeight(weight), 1000);

        ContourArea(font, composite).Should().BeApproximately(
            ContourArea(font, first) + ContourArea(font, second),
            ContourArea(font, composite) / 100);
    }

    // Signed contour areas add up even where components overlap.
    private static double ContourArea(Font font, int glyph)
    {
        var area = 0d;
        foreach (var path in TextBuilder.GeneratePaths([(ushort)glyph], [System.Numerics.Vector2.Zero], new GlyphOptions { Font = font })
            .SelectMany(p => p.Flatten()))
        {
            var points = path.Points.Span;
            for (var i = 0; i < points.Length; i++)
            {
                var next = points[(i + 1) % points.Length];
                area += ((double)points[i].X * next.Y) - ((double)next.X * points[i].Y);
            }
        }

        return Math.Abs(area / 2);
    }

    // Stems only: glyphs built from components do not follow the axis in SixLabors.Fonts 3.2.1.
    private const string StemText = "lllll";

    private static FontSpec GeistAtWeight(float weight)
        => new(["Geist"], Bold: false, Italic: false, [new Starling.Layout.Text.FontVariation("wght", weight)]);

    private static (string FullName, string PostScriptName)? FirstInstalledFace()
    {
        foreach (var family in SystemFonts.Families)
        {
            if (!family.TryGetPaths(out var paths))
            {
                continue;
            }

            foreach (var path in paths.Span)
            {
                if (!path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)
                    && !path.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var description = FontDescription.LoadDescription(path);
                var postScriptName = description.GetNameById(
                    System.Globalization.CultureInfo.InvariantCulture,
                    SixLabors.Fonts.WellKnownIds.KnownNameIds.PostscriptName);
                if (description.FontNameInvariantCulture.Length > 0 && postScriptName.Length > 0)
                {
                    return (description.FontNameInvariantCulture, postScriptName);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// A null registry must behave identically to the legacy parameterless
    /// loader — important because tests, the standalone text measurer, and
    /// any caller without document context all pass <c>null</c>.
    /// </summary>
    [TestMethod]
    public void Null_registry_matches_no_registry_overload()
    {
        var withNull = ImageSharpFontLookup.LoadCollection(webFonts: null);
        var bare = ImageSharpFontLookup.LoadCollection();

        withNull.Families.Select(f => f.Name).OrderBy(n => n)
            .Should().Equal(bare.Families.Select(f => f.Name).OrderBy(n => n),
                "passing a null registry must not change which families load");
    }
}

