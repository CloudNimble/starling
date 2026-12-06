// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Binary;
using Starling.Common.Image;

namespace Starling.Codecs;

/// <summary>
/// Managed decoder for Windows icons (ICO) and cursors (CUR). It decodes one
/// directory entry: a PNG through the host's PNG codec, or a DIB through
/// <see cref="BmpDecoder"/>. The decoded entry's own header gives the size;
/// the directory's size bytes only rank entries.
/// </summary>
internal static class IcoDecoder
{
    private const int DirectoryEntrySize = 16;

    /// <summary>Decodes the entry that best fits <paramref name="desiredSize"/>
    /// pixels: the smallest entry at least that large, else the largest. With
    /// no size, the largest entry, as Chrome and Firefox show for an
    /// <c>&lt;img&gt;</c>. Among equal sizes the deeper colour wins.</summary>
    public static DecodedImage Decode(ReadOnlySpan<byte> bytes, int? desiredSize)
    {
        if (bytes.Length < 6)
        {
            throw new ImageDecodeException("ICO: truncated header.");
        }

        var type = BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]);
        var count = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]), (bytes.Length - 6) / DirectoryEntrySize);
        Entry? best = null;
        for (var i = 0; i < count; i++)
        {
            var dir = bytes.Slice(6 + (i * DirectoryEntrySize), DirectoryEntrySize);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(dir[8..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(dir[12..]);
            if (size == 0 || offset >= bytes.Length || size > bytes.Length - offset)
            {
                continue;
            }

            var entry = new Entry(
                dir[0] == 0 ? 256 : dir[0],
                dir[1] == 0 ? 256 : dir[1],
                type == 1 ? BinaryPrimitives.ReadUInt16LittleEndian(dir[6..]) : 0,
                (int)offset,
                (int)size);
            if (best is null || entry.IsBetterThan(best.Value, desiredSize))
            {
                best = entry;
            }
        }

        if (best is not { } chosen)
        {
            throw new ImageDecodeException("ICO: the directory has no usable entry.");
        }

        var data = bytes.Slice(chosen.Offset, chosen.Length);
        return ImageFormatSniffer.Detect(data) == ImageFormat.Png
            ? NativeImageDecoder.SelectBackend().Decode(data)
            : BmpDecoder.DecodeIconEntry(data);
    }

    private readonly record struct Entry(int Width, int Height, int BitCount, int Offset, int Length)
    {
        private int Area => Width * Height;

        public bool IsBetterThan(Entry other, int? desiredSize)
        {
            if (desiredSize is { } desired)
            {
                var covers = Math.Min(Width, Height) >= desired;
                var otherCovers = Math.Min(other.Width, other.Height) >= desired;
                if (covers != otherCovers)
                {
                    return covers;
                }

                if (covers && Area != other.Area)
                {
                    return Area < other.Area;
                }
            }

            return Area != other.Area ? Area > other.Area : BitCount > other.BitCount;
        }
    }
}
