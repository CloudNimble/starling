// SPDX-License-Identifier: Apache-2.0
namespace Starling.Paint.Canvas;

/// <summary>An approximate Gaussian blur of a single channel: three box blurs
/// per axis, each in time linear in the pixel count whatever the radius.</summary>
internal static class CanvasBlur
{
    /// <summary>The largest standard deviation applied. It bounds how far a
    /// shadow layer extends past its shape.</summary>
    public const double MaxSigma = 128;

    public static void Blur(byte[] channel, int width, int height, double sigma)
    {
        if (!(sigma > 0) || width == 0 || height == 0)
        {
            return;
        }

        var scratch = new byte[channel.Length];
        foreach (var radius in BoxRadii(Math.Min(sigma, MaxSigma)))
        {
            if (radius == 0)
            {
                continue;
            }

            BoxHorizontal(channel, scratch, width, height, radius);
            BoxVertical(scratch, channel, width, height, radius);
        }
    }

    /// <summary>How far the blur spreads a pixel.</summary>
    public static int Extent(double sigma) => sigma > 0 ? (int)Math.Ceiling(3 * Math.Min(sigma, MaxSigma)) : 0;

    // Box widths whose three passes match the variance of the Gaussian.
    private static int[] BoxRadii(double sigma)
    {
        var ideal = Math.Sqrt(12 * sigma * sigma / 3 + 1);
        var lower = (int)Math.Floor(ideal);
        if (lower % 2 == 0)
        {
            lower--;
        }

        var upper = lower + 2;
        var m = (int)Math.Round((12 * sigma * sigma - 3 * lower * lower - 12 * lower - 9) / (-4.0 * lower - 4));
        var radii = new int[3];
        for (var i = 0; i < 3; i++)
        {
            radii[i] = ((i < m ? lower : upper) - 1) / 2;
        }

        return radii;
    }

    private static void BoxHorizontal(byte[] source, byte[] target, int width, int height, int radius)
    {
        var window = 2 * radius + 1;
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            var sum = 0;
            for (var x = -radius; x <= radius; x++)
            {
                sum += At(source, row, width, x);
            }

            for (var x = 0; x < width; x++)
            {
                target[row + x] = (byte)((sum + window / 2) / window);
                sum += At(source, row, width, x + radius + 1) - At(source, row, width, x - radius);
            }
        }
    }

    private static void BoxVertical(byte[] source, byte[] target, int width, int height, int radius)
    {
        var window = 2 * radius + 1;
        for (var x = 0; x < width; x++)
        {
            var sum = 0;
            for (var y = -radius; y <= radius; y++)
            {
                sum += AtColumn(source, x, width, height, y);
            }

            for (var y = 0; y < height; y++)
            {
                target[y * width + x] = (byte)((sum + window / 2) / window);
                sum += AtColumn(source, x, width, height, y + radius + 1) - AtColumn(source, x, width, height, y - radius);
            }
        }
    }

    private static int At(byte[] source, int row, int width, int x) => x >= 0 && x < width ? source[row + x] : 0;

    private static int AtColumn(byte[] source, int x, int width, int height, int y) => y >= 0 && y < height ? source[y * width + x] : 0;
}
