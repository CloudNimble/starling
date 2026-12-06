// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using static Starling.Codecs.Tests.TestImages;

namespace Starling.Codecs.Tests;

/// <summary>BMP decoding through <see cref="NativeImageDecoder"/>. BMP decodes
/// in managed code, so every case runs on every OS.</summary>
[TestClass]
public sealed class BmpDecoderTests
{
    private static readonly (byte, byte, byte)[] Rgb = [(255, 0, 0), (0, 255, 0), (0, 0, 255)];

    [TestMethod]
    public void Decodes1BitPaletteBottomUp()
    {
        // Rows are stored bottom row first and padded to four bytes.
        byte[] pixels = [0b1010_0000, 0, 0, 0, 0b0110_0000, 0, 0, 0];
        var bmp = Bmp(3, 2, 1, BiRgb, pixels, palette: [(0, 0, 0), (255, 255, 255)]);

        using var img = NativeImageDecoder.Decode(bmp);

        img.Width.Should().Be(3);
        img.Height.Should().Be(2);
        PixelAt(img, 0, 0).Should().Be(((byte)0, (byte)0, (byte)0, (byte)255));
        PixelAt(img, 1, 0).Should().Be(((byte)255, (byte)255, (byte)255, (byte)255));
        PixelAt(img, 2, 0).Should().Be(((byte)255, (byte)255, (byte)255, (byte)255));
        PixelAt(img, 0, 1).Should().Be(((byte)255, (byte)255, (byte)255, (byte)255));
        PixelAt(img, 1, 1).Should().Be(((byte)0, (byte)0, (byte)0, (byte)255));
    }

    [TestMethod]
    public void Decodes4BitPalette()
    {
        var bmp = Bmp(2, 1, 4, BiRgb, [0x10, 0, 0, 0], palette: Rgb);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        PixelAt(img, 1, 0).Should().Be(((byte)255, (byte)0, (byte)0, (byte)255));
    }

    [TestMethod]
    public void Decodes8BitPaletteTopDown()
    {
        var bmp = Bmp(1, -2, 8, BiRgb, [2, 0, 0, 0, 1, 0, 0, 0], palette: Rgb);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
        PixelAt(img, 0, 1).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
    }

    [TestMethod]
    public void DecodesRle8WithDeltaAndEndOfLine()
    {
        byte[] rle =
        [
            2, 1, 0, 0,          // bottom row: two pixels of index 1, end of line
            1, 2, 0, 2, 2, 0,    // top row: one pixel of index 2, move right 2
            1, 1, 0, 1,          // one pixel of index 1, end of bitmap
        ];
        var bmp = Bmp(4, 2, 8, BiRle8, rle, palette: Rgb);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
        PixelAt(img, 1, 0).A.Should().Be(0, "pixels a delta skips are transparent");
        PixelAt(img, 2, 0).A.Should().Be(0);
        PixelAt(img, 3, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        PixelAt(img, 0, 1).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        PixelAt(img, 1, 1).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        PixelAt(img, 2, 1).A.Should().Be(0, "pixels after an end of line are transparent");
    }

    [TestMethod]
    public void DecodesRle8AbsoluteRun()
    {
        var bmp = Bmp(3, 1, 8, BiRle8, [0, 3, 0, 1, 2, 0, 0, 1], palette: Rgb);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)255, (byte)0, (byte)0, (byte)255));
        PixelAt(img, 1, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        PixelAt(img, 2, 0).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
    }

    [TestMethod]
    public void DecodesRle4()
    {
        var bmp = Bmp(7, 1, 4, BiRle4, [4, 0x12, 0, 3, 0x21, 0x00, 0, 1], palette: Rgb);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        PixelAt(img, 1, 0).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
        PixelAt(img, 2, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        PixelAt(img, 3, 0).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
        PixelAt(img, 4, 0).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255), "an absolute run of three pixels");
        PixelAt(img, 5, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        PixelAt(img, 6, 0).Should().Be(((byte)255, (byte)0, (byte)0, (byte)255));
    }

    [TestMethod]
    public void Decodes16BitDefault555()
    {
        var bmp = Bmp(2, 1, 16, BiRgb, [0x00, 0x7C, 0x1F, 0x00]);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)255, (byte)0, (byte)0, (byte)255));
        PixelAt(img, 1, 0).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
    }

    [TestMethod]
    public void Decodes16BitBitfields565()
    {
        var bmp = Bmp(1, 1, 16, BiBitfields, [0xE0, 0x07, 0, 0], masks: [0xF800, 0x07E0, 0x001F]);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
    }

    [TestMethod]
    public void Decodes24BitTopDown()
    {
        byte[] pixels = [0, 0, 255, 0, 255, 0, 0, 0, /* row 2 */ 255, 0, 0, 10, 20, 30, 0, 0];
        var bmp = Bmp(2, -2, 24, BiRgb, pixels);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)255, (byte)0, (byte)0, (byte)255));
        PixelAt(img, 1, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        PixelAt(img, 0, 1).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
        PixelAt(img, 1, 1).Should().Be(((byte)30, (byte)20, (byte)10, (byte)255));
    }

    [TestMethod]
    public void Decodes32BitWithZeroAlphaAsOpaque()
    {
        var bmp = Bmp(1, 1, 32, BiRgb, [10, 20, 30, 0]);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)30, (byte)20, (byte)10, (byte)255));
    }

    [TestMethod]
    public void DecodesV5HeaderWithAlphaMask()
    {
        var bmp = Bmp(
            2, 1, 32, BiBitfields, [0, 0, 255, 128, 0, 255, 0, 255],
            masks: [0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000], headerSize: 124);

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)255, (byte)0, (byte)0, (byte)128));
        PixelAt(img, 1, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
    }

    [TestMethod]
    public void DecodesCoreHeader()
    {
        byte[] bmp =
        [
            (byte)'B', (byte)'M', 30, 0, 0, 0, 0, 0, 0, 0, 26, 0, 0, 0,
            12, 0, 0, 0, 1, 0, 1, 0, 1, 0, 24, 0,
            50, 100, 150, 0,
        ];

        using var img = NativeImageDecoder.Decode(bmp);

        PixelAt(img, 0, 0).Should().Be(((byte)150, (byte)100, (byte)50, (byte)255));
    }

    [TestMethod]
    public void TruncatedHeaderThrows()
    {
        var act = () => NativeImageDecoder.Decode("BM\0\0\0\0\0\0\0\0\0\0\0\0\x28\0\0\0"u8);

        act.Should().Throw<ImageDecodeException>();
    }

    [TestMethod]
    public void EveryTruncationDecodesOrThrowsImageDecodeException()
    {
        byte[][] samples =
        [
            Bmp(3, 2, 1, BiRgb, [0b1010_0000, 0, 0, 0, 0b0110_0000, 0, 0, 0], palette: [(0, 0, 0), (255, 255, 255)]),
            Bmp(4, 2, 8, BiRle8, [2, 1, 0, 0, 1, 2, 0, 2, 2, 0, 1, 1, 0, 1], palette: Rgb),
            Bmp(7, 1, 4, BiRle4, [4, 0x12, 0, 3, 0x21, 0x00, 0, 1], palette: Rgb),
            Bmp(1, 1, 16, BiBitfields, [0xE0, 0x07, 0, 0], masks: [0xF800, 0x07E0, 0x001F]),
            Bmp(2, 1, 32, BiBitfields, [0, 0, 255, 128, 0, 255, 0, 255], masks: [0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000], headerSize: 124),
            Fixture("quad.ico"),
        ];

        foreach (var sample in samples)
        {
            for (var length = 1; length < sample.Length; length++)
            {
                try
                {
                    NativeImageDecoder.Decode(sample.AsSpan(0, length)).Dispose();
                }
                catch (ImageDecodeException)
                {
                    // A truncated image may fail, but only with this exception.
                }
            }
        }
    }

    [TestMethod]
    public void HugeDimensionsThrowBeforeAllocating()
    {
        var bmp = Bmp(100_000, 100_000, 24, BiRgb, [0, 0, 0, 0]);

        var act = () => NativeImageDecoder.Decode(bmp);

        act.Should().Throw<ImageDecodeException>();
    }
}
