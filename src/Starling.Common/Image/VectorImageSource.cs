// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Image;

/// <summary>
/// The vector document behind a <see cref="DecodedImage"/>, which can draw at
/// any size. Per CSS Images 3 §5.1 its natural width, height and ratio may
/// each be missing; a present value is positive and in CSS px.
/// </summary>
public sealed class VectorImageSource
{
    private readonly Func<int, int, DecodedImage> _rasterize;

    /// <summary>A source that draws through <paramref name="rasterize"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A natural dimension or the ratio is present but not positive and finite.</exception>
    public VectorImageSource(double? naturalWidth, double? naturalHeight, double? naturalRatio, Func<int, int, DecodedImage> rasterize)
    {
        ArgumentNullException.ThrowIfNull(rasterize);
        Validate(naturalWidth, nameof(naturalWidth));
        Validate(naturalHeight, nameof(naturalHeight));
        Validate(naturalRatio, nameof(naturalRatio));
        NaturalWidth = naturalWidth;
        NaturalHeight = naturalHeight;
        NaturalRatio = naturalRatio;
        _rasterize = rasterize;
    }

    public double? NaturalWidth { get; }

    public double? NaturalHeight { get; }

    /// <summary>Width divided by height.</summary>
    public double? NaturalRatio { get; }

    /// <summary>
    /// Draws the document into a new <paramref name="width"/> by
    /// <paramref name="height"/> px raster, which the caller disposes. The
    /// raster may be smaller when the size exceeds the decoder's limit.
    /// </summary>
    public DecodedImage Rasterize(int width, int height) => _rasterize(width, height);

    private static void Validate(double? value, string name)
    {
        if (value is { } v && (!(v > 0) || double.IsInfinity(v)))
        {
            throw new ArgumentOutOfRangeException(name, v, "A natural dimension must be positive and finite.");
        }
    }
}
