// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Binary;
using AwesomeAssertions;
using Starling.Css.FontLoading;
using Starling.Dom;
using Starling.Spec;
using CssFontFace = Starling.Css.FontLoading.FontFace;

namespace Starling.Paint.Tests;

/// <summary>
/// A tracked document accepts font data only when the registry can decode it
/// for layout and paint, so a face never reports <c>loaded</c> for data that
/// text cannot use.
/// </summary>
[TestClass]
public sealed class ScriptFontFaceDecodeTests
{
    [Spec("css-font-loading-3", "https://drafts.csswg.org/css-font-loading/#font-face-constructor", section: "2.1")]
    [SpecFact]
    public void Binary_data_that_only_passes_the_structural_check_fails_with_a_syntax_error()
    {
        var document = new Document();
        using var registry = new FontFaceRegistry();
        registry.Track(document.Fonts);
        var corrupt = WithClearedTable(OpenSansBytes(), "head");
        var bad = CssFontFace.Create("Bad", corrupt, new FontFaceInit());
        var good = CssFontFace.Create("Good", OpenSansBytes(), new FontFaceInit());

        FontData.IsFont(corrupt).Should().BeTrue("the table directory is intact");
        foreach (var face in new[] { bad, good })
        {
            face.BeginDataLoad();
            face.CompleteDataLoad(document.Fonts.AcceptsFontData);
        }

        bad.Status.Should().Be(FontFaceLoadStatus.Error);
        bad.Error.Should().Be(FontFaceLoadError.Syntax);
        good.Status.Should().Be(FontFaceLoadStatus.Loaded);
    }

    [Spec("css-font-loading-3", "https://drafts.csswg.org/css-font-loading/#font-face-load", section: "2.2")]
    [SpecFact]
    public void Url_load_skips_data_the_registry_cannot_decode()
    {
        var document = new Document();
        using var registry = new FontFaceRegistry();
        registry.Track(document.Fonts);
        var face = CssFontFace.Create("Fetched", "url(a.ttf), url(b.ttf)", new FontFaceInit(), "https://example.com/");
        face.TryBeginLoad();

        face.CompleteLoad(WithClearedTable(OpenSansBytes(), "maxp"), document.Fonts.AcceptsFontData).Should().BeFalse();
        face.Status.Should().Be(FontFaceLoadStatus.Loading);
        face.CompleteLoad(OpenSansBytes(), document.Fonts.AcceptsFontData).Should().BeTrue();
        face.Status.Should().Be(FontFaceLoadStatus.Loaded);
    }

    /// <summary>A copy of <paramref name="font"/> whose <paramref name="tag"/>
    /// table data is zeroed. The table directory still describes valid bounds.</summary>
    private static byte[] WithClearedTable(byte[] font, string tag)
    {
        var copy = (byte[])font.Clone();
        int tables = BinaryPrimitives.ReadUInt16BigEndian(copy.AsSpan(4));
        for (var i = 0; i < tables; i++)
        {
            var record = copy.AsSpan(12 + (16 * i), 16);
            if (System.Text.Encoding.ASCII.GetString(record[..4]) == tag)
            {
                var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
                var length = (int)BinaryPrimitives.ReadUInt32BigEndian(record[12..]);
                copy.AsSpan(offset, length).Clear();
            }
        }

        return copy;
    }

    private static byte[] OpenSansBytes()
    {
        var assembly = typeof(FontFaceRegistry).Assembly;
        var resource = assembly.GetManifestResourceNames().First(n => n.EndsWith("OpenSans-Regular.ttf", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
