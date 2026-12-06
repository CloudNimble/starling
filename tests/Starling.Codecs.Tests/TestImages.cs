// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Binary;
using System.IO.Compression;

namespace Starling.Codecs.Tests;

/// <summary>Builds small encoded images byte by byte for decoder tests.</summary>
internal static class TestImages
{
    public const int BiRgb = 0;
    public const int BiRle8 = 1;
    public const int BiRle4 = 2;
    public const int BiBitfields = 3;

    public static byte[] Fixture(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "testdata", "images", name);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Fixture '{name}' is not in the test output.", path);
        }

        return File.ReadAllBytes(path);
    }

    /// <summary>A BMP file: file header, a BITMAPINFOHEADER or larger
    /// <paramref name="headerSize"/>, optional masks, palette and pixel data.
    /// A negative <paramref name="height"/> stores rows top-down.</summary>
    public static byte[] Bmp(
        int width, int height, int bitCount, int compression, byte[] pixels,
        (byte R, byte G, byte B)[]? palette = null, uint[]? masks = null, int headerSize = 40)
    {
        var dib = Dib(width, height, bitCount, compression, pixels, palette, masks, headerSize);
        var pixelOffset = 14 + dib.Length - pixels.Length;
        var file = new byte[14 + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), pixelOffset);
        dib.CopyTo(file, 14);
        return file;
    }

    /// <summary>A device-independent bitmap: header, masks, palette, pixels.
    /// Masks are written after a 40-byte header and inside a larger one.</summary>
    public static byte[] Dib(
        int width, int height, int bitCount, int compression, byte[] pixels,
        (byte R, byte G, byte B)[]? palette = null, uint[]? masks = null, int headerSize = 40)
    {
        var maskBytes = masks is not null && headerSize == 40 ? masks.Length * 4 : 0;
        var paletteBytes = (palette?.Length ?? 0) * 4;
        var dib = new byte[headerSize + maskBytes + paletteBytes + pixels.Length];
        var span = dib.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(span, headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], height);
        BinaryPrimitives.WriteInt16LittleEndian(span[12..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[14..], (short)bitCount);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], compression);
        BinaryPrimitives.WriteInt32LittleEndian(span[20..], pixels.Length);
        BinaryPrimitives.WriteInt32LittleEndian(span[32..], palette?.Length ?? 0);
        var at = 40;
        if (masks is not null)
        {
            for (var i = 0; i < masks.Length; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(span[(40 + (i * 4))..], masks[i]);
            }

            at += maskBytes;
        }

        at = Math.Max(at, headerSize);
        foreach (var (r, g, b) in palette ?? [])
        {
            dib[at] = b;
            dib[at + 1] = g;
            dib[at + 2] = r;
            at += 4;
        }

        pixels.CopyTo(dib, at);
        return dib;
    }

    /// <summary>An ICO (type 1) or CUR (type 2) file holding the given
    /// encoded entries. Directory sizes come from the entry tuple.</summary>
    public static byte[] Icon(int type, params (int Width, int Height, int BitCount, byte[] Data)[] entries)
    {
        var header = 6 + (entries.Length * 16);
        var file = new byte[header + entries.Sum(e => e.Data.Length)];
        var span = file.AsSpan();
        BinaryPrimitives.WriteInt16LittleEndian(span[2..], (short)type);
        BinaryPrimitives.WriteInt16LittleEndian(span[4..], (short)entries.Length);
        var offset = header;
        for (var i = 0; i < entries.Length; i++)
        {
            var (width, height, bitCount, data) = entries[i];
            var dir = span[(6 + (i * 16))..];
            dir[0] = (byte)(width >= 256 ? 0 : width);
            dir[1] = (byte)(height >= 256 ? 0 : height);
            BinaryPrimitives.WriteInt16LittleEndian(dir[4..], (short)(type == 1 ? 1 : 3));
            BinaryPrimitives.WriteInt16LittleEndian(dir[6..], (short)(type == 1 ? bitCount : 5));
            BinaryPrimitives.WriteInt32LittleEndian(dir[8..], data.Length);
            BinaryPrimitives.WriteInt32LittleEndian(dir[12..], offset);
            data.CopyTo(file, offset);
            offset += data.Length;
        }

        return file;
    }

    /// <summary>A non-interlaced 8-bit RGBA PNG of one colour.</summary>
    public static byte[] SolidPng(int width, int height, byte r, byte g, byte b, byte a)
    {
        var row = new byte[1 + (width * 4)];
        for (var x = 0; x < width; x++)
        {
            var i = 1 + (x * 4);
            row[i] = r;
            row[i + 1] = g;
            row[i + 2] = b;
            row[i + 3] = a;
        }

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                z.Write(row);
            }
        }

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR"u8, ihdr);
        WriteChunk(png, "IDAT"u8, compressed.ToArray());
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    public static (byte R, byte G, byte B, byte A) PixelAt(Starling.Common.Image.DecodedImage image, int x, int y)
    {
        var i = ((y * image.Width) + x) * 4;
        var px = image.Pixels.Span;
        return (px[i], px[i + 1], px[i + 2], px[i + 3]);
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        stream.Write(word);
        stream.Write(type);
        stream.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(word, Crc32([.. type, .. data]));
        stream.Write(word);
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
