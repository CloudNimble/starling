// SPDX-License-Identifier: Apache-2.0
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Starling.Common.Image;

namespace Starling.Codecs.Linux;

/// <summary>
/// AVIF decode via <c>libavif.so.16</c>, the libavif 1.x ABI that Debian 13
/// and Ubuntu 24.04 package as <c>libavif16</c>. libavif converts 8, 10 and
/// 12-bit YUV with any alpha plane to straight-alpha RGBA8888. Like the
/// other Linux decoders it does not apply the image's colour profile.
/// </summary>
[SupportedOSPlatform("linux")]
internal static partial class LibAvifDecoder
{
    private const string LibAvif = "libavif.so.16";
    private const int AvifResultOk = 0;
    private const int AvifRgbFormatRgba = 1;

    /// <summary>Mirror of libavif's <c>avifRGBImage</c>. The layout is fixed
    /// for the soname: libavif bumps it on an incompatible change.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct AvifRgbImage
    {
        public uint Width;
        public uint Height;
        public uint Depth;
        public int Format;
        public int ChromaUpsampling;
        public int ChromaDownsampling;
        public int AvoidLibYuv;
        public int IgnoreAlpha;
        public int AlphaPremultiplied;
        public int IsFloat;
        public int MaxThreads;
        public nint Pixels;
        public uint RowBytes;
    }

    public static unsafe DecodedImage Decode(ReadOnlySpan<byte> bytes)
    {
        nint decoder = avifDecoderCreate();
        if (decoder == 0)
        {
            throw new ImageDecodeException("libavif: avifDecoderCreate returned null.");
        }

        nint image = 0;
        try
        {
            image = avifImageCreateEmpty();
            if (image == 0)
            {
                throw new ImageDecodeException("libavif: avifImageCreateEmpty returned null.");
            }

            fixed (byte* src = bytes)
            {
                var result = avifDecoderReadMemory(decoder, image, (nint)src, (nuint)bytes.Length);
                if (result != AvifResultOk)
                {
                    throw new ImageDecodeException($"libavif: avifDecoderReadMemory failed ({ResultText(result)}).");
                }
            }

            // avifImage begins with uint32 width, height and depth in every 1.x release.
            var width = (uint)Marshal.ReadInt32(image, 0);
            var height = (uint)Marshal.ReadInt32(image, 4);
            var (w, h, _) = NativeImageDecoder.ValidateDecodedDimensions(width, height);
            var decoded = image;
            return DecodedImage.CreatePooled(w, h, span =>
            {
                var rgb = default(AvifRgbImage);
                avifRGBImageSetDefaults(ref rgb, decoded);
                if (rgb.Width != (uint)w || rgb.Height != (uint)h)
                {
                    throw new ImageDecodeException("libavif: avifRGBImage layout does not match libavif.so.16.");
                }

                rgb.Depth = 8;
                rgb.Format = AvifRgbFormatRgba;
                rgb.IgnoreAlpha = 0;
                rgb.AlphaPremultiplied = 0;
                rgb.RowBytes = (uint)w * 4;
                fixed (byte* dst = span)
                {
                    rgb.Pixels = (nint)dst;
                    var result = avifImageYUVToRGB(decoded, ref rgb);
                    if (result != AvifResultOk)
                    {
                        throw new ImageDecodeException($"libavif: avifImageYUVToRGB failed ({ResultText(result)}).");
                    }
                }
            });
        }
        finally
        {
            if (image != 0)
            {
                avifImageDestroy(image);
            }

            avifDecoderDestroy(decoder);
        }
    }

    private static string ResultText(int result)
    {
        nint text = avifResultToString(result);
        return text == 0 ? $"result {result}" : Marshal.PtrToStringUTF8(text) ?? $"result {result}";
    }

    [LibraryImport(LibAvif)]
    private static partial nint avifDecoderCreate();

    [LibraryImport(LibAvif)]
    private static partial void avifDecoderDestroy(nint decoder);

    [LibraryImport(LibAvif)]
    private static partial int avifDecoderReadMemory(nint decoder, nint image, nint data, nuint size);

    [LibraryImport(LibAvif)]
    private static partial nint avifImageCreateEmpty();

    [LibraryImport(LibAvif)]
    private static partial void avifImageDestroy(nint image);

    [LibraryImport(LibAvif)]
    private static partial void avifRGBImageSetDefaults(ref AvifRgbImage rgb, nint image);

    [LibraryImport(LibAvif)]
    private static partial int avifImageYUVToRGB(nint image, ref AvifRgbImage rgb);

    [LibraryImport(LibAvif)]
    private static partial nint avifResultToString(int result);
}
