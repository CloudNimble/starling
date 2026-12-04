// SPDX-License-Identifier: Apache-2.0
namespace Starling.Layout.Block;

/// <summary>
/// A set of adjoining vertical margins (CSS 2.2 §8.3.1). They collapse to the
/// largest positive margin plus the most negative one.
/// </summary>
internal readonly record struct MarginStrut(double Positive, double Negative)
{
    public static MarginStrut Of(double margin) => margin >= 0 ? new(margin, 0) : new(0, margin);

    public MarginStrut Append(MarginStrut other)
        => new(Math.Max(Positive, other.Positive), Math.Min(Negative, other.Negative));

    public double Collapsed => Positive + Negative;
}
