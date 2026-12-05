// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Binary;

namespace Starling.Css.FontLoading;

/// <summary>
/// Checks that bytes hold a single font in a container the paint stack reads:
/// OpenType or TrueType (sfnt), WOFF 1.0 or WOFF 2.0. The table directory must
/// lie inside the data and name the tables every font needs to draw text.
/// Glyph data is decoded later, when the face is registered for paint.
/// </summary>
public static class FontData
{
    private const uint TrueTypeVersion = 0x00010000;
    private const uint TrueTag = 0x74727565;   // 'true'
    private const uint OpenTypeTag = 0x4F54544F; // 'OTTO'
    private const uint WoffTag = 0x774F4646;   // 'wOFF'
    private const uint Woff2Tag = 0x774F4632;  // 'wOF2'

    private static readonly uint[] s_requiredTables =
    [
        Tag("cmap"), Tag("head"), Tag("hhea"), Tag("hmtx"), Tag("maxp"),
    ];

    // WOFF 2.0 §5.1: the known-table tags, indexed by the low six flag bits.
    private static readonly string[] s_woff2KnownTags =
    [
        "cmap", "head", "hhea", "hmtx", "maxp", "name", "OS/2", "post", "cvt ", "fpgm", "glyf", "loca", "prep", "CFF ", "VORG", "EBDT",
        "EBLC", "gasp", "hdmx", "kern", "LTSH", "PCLT", "VDMX", "vhea", "vmtx", "BASE", "GDEF", "GPOS", "GSUB", "EBSC", "JSTF", "MATH",
        "CBDT", "CBLC", "COLR", "CPAL", "SVG ", "sbix", "acnt", "avar", "bdat", "bloc", "bsln", "cvar", "fdsc", "feat", "fmtx", "fvar",
        "gvar", "hsty", "just", "lcar", "mort", "morx", "opbd", "prop", "trak", "Zapf", "Silf", "Glat", "Gloc", "Feat", "Sill",
    ];

    /// <summary>True when <paramref name="data"/> parses as a font.</summary>
    public static bool IsFont(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            return false;
        }

        return BinaryPrimitives.ReadUInt32BigEndian(data) switch
        {
            TrueTypeVersion or TrueTag or OpenTypeTag => IsSfnt(data),
            WoffTag => IsWoff(data),
            Woff2Tag => IsWoff2(data),
            _ => false,
        };
    }

    private static bool IsSfnt(ReadOnlySpan<byte> data)
    {
        int numTables = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
        if (numTables == 0 || 12 + (16 * numTables) > data.Length)
        {
            return false;
        }

        var tags = new uint[numTables];
        for (var i = 0; i < numTables; i++)
        {
            var record = data.Slice(12 + (16 * i), 16);
            var offset = BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
            var length = BinaryPrimitives.ReadUInt32BigEndian(record[12..]);
            if ((ulong)offset + length > (ulong)data.Length)
            {
                return false;
            }

            tags[i] = BinaryPrimitives.ReadUInt32BigEndian(record);
        }

        return HasRequiredTables(tags);
    }

    // WOFF 1.0 §3–§4: a 44-byte header, then 20-byte table directory entries.
    private static bool IsWoff(ReadOnlySpan<byte> data)
    {
        if (data.Length < 44 || BinaryPrimitives.ReadUInt32BigEndian(data[8..]) != (uint)data.Length)
        {
            return false;
        }

        int numTables = BinaryPrimitives.ReadUInt16BigEndian(data[12..]);
        if (numTables == 0 || 44 + (20 * numTables) > data.Length)
        {
            return false;
        }

        var tags = new uint[numTables];
        for (var i = 0; i < numTables; i++)
        {
            var entry = data.Slice(44 + (20 * i), 20);
            var offset = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            var compLength = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            var origLength = BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
            if ((ulong)offset + compLength > (ulong)data.Length || compLength > origLength)
            {
                return false;
            }

            tags[i] = BinaryPrimitives.ReadUInt32BigEndian(entry);
        }

        return HasRequiredTables(tags);
    }

    // WOFF 2.0 §4–§5: a 48-byte header, then a variable-length table directory.
    private static bool IsWoff2(ReadOnlySpan<byte> data)
    {
        if (data.Length < 48 || BinaryPrimitives.ReadUInt32BigEndian(data[8..]) != (uint)data.Length)
        {
            return false;
        }

        int numTables = BinaryPrimitives.ReadUInt16BigEndian(data[12..]);
        var compressedLength = BinaryPrimitives.ReadUInt32BigEndian(data[20..]);
        if (numTables == 0)
        {
            return false;
        }

        var tags = new uint[numTables];
        var position = 48;
        for (var i = 0; i < numTables; i++)
        {
            if (position >= data.Length)
            {
                return false;
            }

            var flags = data[position++];
            var index = flags & 0x3F;
            if (index == 63)
            {
                if (position + 4 > data.Length)
                {
                    return false;
                }

                tags[i] = BinaryPrimitives.ReadUInt32BigEndian(data[position..]);
                position += 4;
            }
            else if (index < s_woff2KnownTags.Length)
            {
                tags[i] = Tag(s_woff2KnownTags[index]);
            }
            else
            {
                return false;
            }

            if (!TryReadBase128(data, ref position, out _))
            {
                return false;
            }

            // glyf and loca are transformed at version 0; every other table at a nonzero version.
            var version = (flags >> 6) & 0x3;
            var isGlyfOrLoca = tags[i] == Tag("glyf") || tags[i] == Tag("loca");
            if ((isGlyfOrLoca ? version == 0 : version != 0) && !TryReadBase128(data, ref position, out _))
            {
                return false;
            }
        }

        return (ulong)position + compressedLength <= (ulong)data.Length && HasRequiredTables(tags);
    }

    // WOFF 2.0 §4.1 UIntBase128: at most five bytes, no leading zero byte, fits in 32 bits.
    private static bool TryReadBase128(ReadOnlySpan<byte> data, ref int position, out uint value)
    {
        value = 0;
        for (var i = 0; i < 5; i++)
        {
            if (position >= data.Length)
            {
                return false;
            }

            var b = data[position++];
            if (i == 0 && b == 0x80)
            {
                return false;
            }

            if ((value & 0xFE000000) != 0)
            {
                return false;
            }

            value = (value << 7) | (uint)(b & 0x7F);
            if ((b & 0x80) == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasRequiredTables(uint[] tags)
    {
        foreach (var required in s_requiredTables)
        {
            if (Array.IndexOf(tags, required) < 0)
            {
                return false;
            }
        }

        return true;
    }

    private static uint Tag(string tag) =>
        ((uint)tag[0] << 24) | ((uint)tag[1] << 16) | ((uint)tag[2] << 8) | tag[3];
}
