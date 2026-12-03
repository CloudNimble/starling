// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Image;

namespace Starling.Codecs;

/// <summary>
/// Managed GIF87a/GIF89a decoder. <see cref="NativeImageDecoder"/> routes every
/// GIF here on all platforms, before backend selection: Linux has no system
/// GIF codec, and WIC returns the first frame at its own size. It returns the
/// first frame composited onto a transparent canvas of the logical screen
/// size. Later frames and their timing are ignored.
/// </summary>
internal static class GifDecoder
{
    private const int MaxCodeSize = 12;
    private const int MaxCodes = 1 << MaxCodeSize;

    public static DecodedImage Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 13)
        {
            throw new ImageDecodeException("GIF: truncated header.");
        }

        var (width, height, _) = NativeImageDecoder.ValidateDecodedDimensions(
            bytes[6] | (bytes[7] << 8), bytes[8] | (bytes[9] << 8));
        byte[] src = bytes.ToArray();
        return DecodedImage.CreatePooled(width, height, canvas => DecodeFirstFrame(src, width, height, canvas));
    }

    private static void DecodeFirstFrame(byte[] src, int width, int height, Span<byte> canvas)
    {
        canvas.Clear();
        int pos = 10;
        byte screenFlags = src[pos];
        pos += 3; // flags, background index (browsers keep the canvas transparent), aspect ratio
        int globalTable = -1, globalSize = 0;
        if ((screenFlags & 0x80) != 0)
        {
            globalTable = pos;
            globalSize = 2 << (screenFlags & 7);
            pos += globalSize * 3;
        }

        int transparent = -1;
        while (pos < src.Length)
        {
            byte block = src[pos++];
            if (block == 0x21)
            {
                if (pos >= src.Length)
                {
                    break;
                }

                byte label = src[pos++];
                if (label == 0xF9 && pos + 4 < src.Length && src[pos] >= 4)
                {
                    transparent = (src[pos + 1] & 1) != 0 ? src[pos + 4] : -1;
                }

                pos = SkipSubBlocks(src, pos);
                continue;
            }

            if (block != 0x2C)
            {
                break; // trailer (0x3B) or garbage
            }

            if (pos + 9 > src.Length)
            {
                break;
            }

            int left = src[pos] | (src[pos + 1] << 8);
            int top = src[pos + 2] | (src[pos + 3] << 8);
            int frameW = src[pos + 4] | (src[pos + 5] << 8);
            int frameH = src[pos + 6] | (src[pos + 7] << 8);
            byte frameFlags = src[pos + 8];
            pos += 9;
            int table = globalTable, tableSize = globalSize;
            if ((frameFlags & 0x80) != 0)
            {
                table = pos;
                tableSize = 2 << (frameFlags & 7);
                pos += tableSize * 3;
            }

            if (table < 0 || pos >= src.Length)
            {
                throw new ImageDecodeException("GIF: first frame has no color table or image data.");
            }

            tableSize = Math.Min(tableSize, (src.Length - table) / 3);
            NativeImageDecoder.ValidateDecodedDimensions(frameW, frameH);
            var indices = new byte[frameW * frameH];
            var count = DecompressLzw(src, pos, indices);
            bool interlaced = (frameFlags & 0x40) != 0;
            for (int p = 0; p < count; p++)
            {
                int index = indices[p];
                if (index == transparent || index >= tableSize)
                {
                    continue;
                }

                int x = left + (p % frameW);
                int y = top + InterlacedRow(p / frameW, frameH, interlaced);
                if (x >= width || y >= height)
                {
                    continue;
                }

                int o = (y * width + x) * 4;
                int c = table + index * 3;
                canvas[o] = src[c];
                canvas[o + 1] = src[c + 1];
                canvas[o + 2] = src[c + 2];
                canvas[o + 3] = 255;
            }

            return;
        }

        throw new ImageDecodeException("GIF: no image frame.");
    }

    /// <summary>Maps the n-th stored row to its display row (GIF interlace uses four passes).</summary>
    private static int InterlacedRow(int n, int height, bool interlaced)
    {
        if (!interlaced)
        {
            return n;
        }

        ReadOnlySpan<int> starts = [0, 4, 2, 1];
        ReadOnlySpan<int> steps = [8, 8, 4, 2];
        for (int pass = 0; pass < 4; pass++)
        {
            int rows = (height - starts[pass] + steps[pass] - 1) / steps[pass];
            if (n < rows)
            {
                return starts[pass] + n * steps[pass];
            }

            n -= rows;
        }

        return height; // out of range; the caller drops it
    }

    private static int SkipSubBlocks(byte[] src, int pos)
    {
        while (pos < src.Length)
        {
            int size = src[pos++];
            if (size == 0)
            {
                break;
            }

            pos += size;
        }

        return pos;
    }

    /// <summary>
    /// Decodes the LZW stream that starts at the minimum-code-size byte into
    /// <paramref name="output"/> and returns the number of indices written.
    /// Truncated or corrupt data stops the decode; the rest stays transparent,
    /// as browsers render a partly received frame.
    /// </summary>
    private static int DecompressLzw(byte[] src, int pos, byte[] output)
    {
        int minCodeSize = src[pos++];
        if (minCodeSize is < 1 or > 11)
        {
            throw new ImageDecodeException($"GIF: invalid LZW minimum code size {minCodeSize}.");
        }

        var prefix = new short[MaxCodes];
        var suffix = new byte[MaxCodes];
        var stack = new byte[MaxCodes + 1];
        int clear = 1 << minCodeSize;
        int end = clear + 1;
        for (int i = 0; i < clear; i++)
        {
            suffix[i] = (byte)i;
        }

        int codeSize = minCodeSize + 1;
        int next = clear + 2;
        int prev = -1;
        byte first = 0;
        int written = 0;
        int blockLeft = 0;
        int bits = 0, bitCount = 0;
        while (written < output.Length)
        {
            while (bitCount < codeSize)
            {
                if (blockLeft == 0)
                {
                    if (pos >= src.Length || src[pos] == 0)
                    {
                        return written;
                    }

                    blockLeft = src[pos++];
                }

                if (pos >= src.Length)
                {
                    return written;
                }

                bits |= src[pos++] << bitCount;
                bitCount += 8;
                blockLeft--;
            }

            int code = bits & ((1 << codeSize) - 1);
            bits >>= codeSize;
            bitCount -= codeSize;

            if (code == clear)
            {
                codeSize = minCodeSize + 1;
                next = clear + 2;
                prev = -1;
                continue;
            }

            if (code == end)
            {
                break;
            }

            if (prev < 0)
            {
                if (code >= clear)
                {
                    break;
                }

                output[written++] = (byte)code;
                prev = code;
                first = (byte)code;
                continue;
            }

            int current = code;
            int sp = 0;
            if (code >= next)
            {
                if (code > next)
                {
                    break;
                }

                stack[sp++] = first;
                code = prev;
            }

            while (code > end)
            {
                stack[sp++] = suffix[code];
                code = prefix[code];
            }

            first = suffix[code];
            stack[sp++] = first;
            while (sp > 0 && written < output.Length)
            {
                output[written++] = stack[--sp];
            }

            if (next < MaxCodes)
            {
                prefix[next] = (short)prev;
                suffix[next] = first;
                next++;
                if (next == 1 << codeSize && codeSize < MaxCodeSize)
                {
                    codeSize++;
                }
            }

            prev = current;
        }

        return written;
    }
}
