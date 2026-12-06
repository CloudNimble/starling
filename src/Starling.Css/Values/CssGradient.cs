namespace Starling.Css.Values;

/// <summary>
/// Typed value for the CSS Images 3 and 4 <c>&lt;gradient&gt;</c> functions
/// (<see href="https://www.w3.org/TR/css-images-3/#gradients">§3</see>):
/// <c>linear-gradient</c>, <c>radial-gradient</c> and <c>conic-gradient</c>
/// and their <c>repeating-</c> variants. <see cref="CssGradientParser"/>
/// builds it from a generic <see cref="CssFunctionValue"/>.
/// <para>
/// For a conic gradient, <see cref="Line"/> holds the <c>from &lt;angle&gt;</c>
/// in <see cref="CssGradientLine.AngleDegrees"/>, clockwise from straight up.
/// Color-stop positions are fractions of a turn: an angle stop is stored as
/// <c>deg / 360</c> of 100%.
/// </para>
/// <para>
/// <see cref="Position"/> is the <c>at &lt;position&gt;</c> centre of a radial
/// or conic gradient; null means <c>center</c>. <see cref="Interpolation"/> is
/// the CSS Color 4 <c>in &lt;colorspace&gt;</c> choice; null interpolates in
/// sRGB.
/// </para>
/// </summary>
public sealed record CssGradient(
    CssGradientKind Kind,
    bool Repeating,
    IReadOnlyList<CssColorStop> Stops,
    CssGradientLine? Line = null,
    BackgroundPosition? Position = null,
    GradientInterpolationMethod? Interpolation = null) : CssValue
{
    /// <summary>The ending shape of a radial gradient; unused by the other kinds.</summary>
    public CssRadialShape Shape { get; init; } = CssRadialShape.Default;

    /// <summary>True when the gradient has at least one color stop to paint.</summary>
    public bool IsPaintable => Stops.Count >= 1;
}

/// <summary>
/// CSS Color 4 §12.3 — the <c>in &lt;colorspace&gt;</c> prelude of a gradient.
/// Holds the color space to interpolate in. For polar spaces (oklch, hsl,
/// hwb, lch) it also holds the hue interpolation strategy.
/// </summary>
public sealed record GradientInterpolationMethod(
    GradientColorSpace ColorSpace,
    HueInterpolationMethod HueMethod = HueInterpolationMethod.Shorter);

/// <summary>
/// CSS Color 4 §12.3 — color spaces for gradient interpolation. Display-P3,
/// A98-RGB, ProPhoto, Rec2020 and the XYZ spaces interpolate in sRGB.
/// </summary>
public enum GradientColorSpace
{
    /// <summary>Premultiplied sRGB (default for CSS Images 3 gradients).</summary>
    Srgb,
    /// <summary>sRGB (straight alpha, linear interpolation in sRGB).</summary>
    SrgbLinear,
    /// <summary>Oklab (CSS Color 4 default for Level 4 gradients).</summary>
    Oklab,
    /// <summary>Oklch (polar Oklab).</summary>
    Oklch,
    /// <summary>HSL (hue-saturation-lightness).</summary>
    Hsl,
    /// <summary>HWB (hue-whiteness-blackness).</summary>
    Hwb,
    /// <summary>CIELAB (Lab).</summary>
    Lab,
    /// <summary>CIELCh (polar Lab).</summary>
    Lch,
    /// <summary>Display-P3.</summary>
    DisplayP3,
    /// <summary>A98-RGB (Adobe RGB).</summary>
    A98Rgb,
    /// <summary>ProPhoto RGB.</summary>
    ProphotoRgb,
    /// <summary>Rec 2020.</summary>
    Rec2020,
    /// <summary>XYZ with D50 white point.</summary>
    XyzD50,
    /// <summary>XYZ with D65 white point.</summary>
    XyzD65,
}

/// <summary>
/// CSS Color 4 §12.4 — hue interpolation strategy for polar color spaces
/// (oklch, hsl, hwb, lch). Controls how the hue angle wraps around the circle.
/// </summary>
public enum HueInterpolationMethod
{
    /// <summary>Take the shortest arc (the default). If the difference is exactly 180deg, go counter-clockwise.</summary>
    Shorter,
    /// <summary>Take the longer arc.</summary>
    Longer,
    /// <summary>Always increase the hue angle.</summary>
    Increasing,
    /// <summary>Always decrease the hue angle.</summary>
    Decreasing,
}

/// <summary>
/// CSS Images 4 §3.4 — a color-stop transition hint. A bare
/// <c>&lt;length-percentage&gt;</c> between two color stops that moves the
/// midpoint of the transition. The color at the hint position is the midpoint
/// between the surrounding stops. A power-curve skew makes the transition
/// speed up or slow down around it. The hint sits in the
/// <see cref="CssColorStop"/> list between real stops, marked by
/// <see cref="CssColorStop.IsHint"/>.
/// </summary>
public static class CssTransitionHint
{
    /// <summary>
    /// Creates a hint entry: a <see cref="CssColorStop"/> with
    /// <see cref="CssColorStop.IsHint"/> set, a transparent-black sentinel
    /// color, and the hint position in <see cref="CssColorStop.Position"/>.
    /// </summary>
    public static CssColorStop Create(CssGradientStopPosition position)
        => new(IsHint: true, Color: new CssColor(0, 0, 0, 0), Position: position);
}

/// <summary>One color stop: a color and an optional position. When
/// <see cref="Position"/> is null the stop is spread evenly at paint time per
/// CSS Images 3 §3.4.3. When <see cref="IsHint"/> is true this entry is a CSS
/// Images 4 transition hint. The backend applies a power-curve skew at the
/// hint position.</summary>
public sealed record CssColorStop(CssColor Color, CssGradientStopPosition? Position = null, bool IsHint = false);

public enum CssGradientKind
{
    Linear,
    Radial,
    Conic,
}

/// <summary>The direction of a linear gradient. Either an explicit
/// <c>&lt;angle&gt;</c> (clockwise from "to top", so 0deg points up) or a
/// <c>to &lt;side-or-corner&gt;</c> keyword pair.</summary>
public sealed record CssGradientLine
{
    /// <summary>Angle in degrees, clockwise from straight up (CSS convention:
    /// 0deg = "to top", 90deg = "to right"). Null when a side or corner is
    /// set.</summary>
    public double? AngleDegrees { get; init; }

    /// <summary>Horizontal side component for <c>to &lt;side-or-corner&gt;</c>.</summary>
    public CssGradientSideX SideX { get; init; } = CssGradientSideX.None;

    /// <summary>Vertical side component for <c>to &lt;side-or-corner&gt;</c>.</summary>
    public CssGradientSideY SideY { get; init; } = CssGradientSideY.None;

    public bool IsAngle => AngleDegrees is not null;

    public static CssGradientLine FromAngle(double degrees) => new() { AngleDegrees = degrees };

    public static CssGradientLine FromSide(CssGradientSideX x, CssGradientSideY y) => new() { SideX = x, SideY = y };

    /// <summary>Resolves the gradient line to an angle in degrees, clockwise
    /// from "to top". A <c>to &lt;side-or-corner&gt;</c> uses the box's aspect
    /// ratio per CSS Images 3 §3.1. For corners the angle points toward the
    /// corner.</summary>
    public double ToDegrees(double boxWidth, double boxHeight)
    {
        if (AngleDegrees is { } a)
        {
            return a;
        }

        // Pure sides.
        if (SideX == CssGradientSideX.None)
        {
            return SideY switch
            {
                CssGradientSideY.Top => 0,
                CssGradientSideY.Bottom => 180,
                _ => 180, // default `to bottom`
            };
        }
        if (SideY == CssGradientSideY.None)
        {
            return SideX switch
            {
                CssGradientSideX.Right => 90,
                CssGradientSideX.Left => 270,
                _ => 180,
            };
        }

        // Corner: the gradient line points so that the line is perpendicular to
        // the line joining the two opposite corners (CSS Images 3 §3.1). We
        // approximate using the box-diagonal angle, which is correct for the
        // common corner cases.
        var w = boxWidth <= 0 ? 1 : boxWidth;
        var h = boxHeight <= 0 ? 1 : boxHeight;
        var diag = Math.Atan2(w, h) * 180.0 / Math.PI; // angle of the corner direction from vertical
        return (SideX, SideY) switch
        {
            (CssGradientSideX.Right, CssGradientSideY.Top) => diag,
            (CssGradientSideX.Right, CssGradientSideY.Bottom) => 180 - diag,
            (CssGradientSideX.Left, CssGradientSideY.Bottom) => 180 + diag,
            (CssGradientSideX.Left, CssGradientSideY.Top) => 360 - diag,
            _ => 180,
        };
    }
}

public enum CssGradientSideX { None, Left, Right }

public enum CssGradientSideY { None, Top, Bottom }

/// <summary>
/// The ending shape and size of a radial gradient (CSS Images 3 §3.2.1): a
/// circle or an ellipse, sized by an extent keyword or by explicit radii.
/// </summary>
public abstract record CssRadialShape
{
    private CssRadialShape()
    {
    }

    /// <summary><c>ellipse farthest-corner</c>, the shape when none is given.</summary>
    public static CssRadialShape Default { get; } = new EllipseExtent(CssRadialExtent.FarthestCorner);

    /// <summary>A circle whose radius reaches the side or corner <see cref="Extent"/> names.</summary>
    public sealed record CircleExtent(CssRadialExtent Extent) : CssRadialShape;

    /// <summary>A circle of a fixed radius in CSS px, zero or more.</summary>
    public sealed record Circle(double Radius) : CssRadialShape;

    /// <summary>An ellipse whose radii reach the side or corner <see cref="Extent"/> names.</summary>
    public sealed record EllipseExtent(CssRadialExtent Extent) : CssRadialShape;

    /// <summary>
    /// An ellipse of explicit radii, zero or more. Percentages are of the
    /// gradient box width for <see cref="RadiusX"/> and of its height for
    /// <see cref="RadiusY"/>.
    /// </summary>
    public sealed record Ellipse(LinearLengthPercentage RadiusX, LinearLengthPercentage RadiusY) : CssRadialShape;
}

/// <summary>CSS Images 3 §3.2.2 <c>&lt;radial-extent&gt;</c>.</summary>
public enum CssRadialExtent
{
    ClosestSide,
    ClosestCorner,
    FarthestSide,
    FarthestCorner,
}

/// <summary>
/// A color-stop position along the gradient line: CSS px plus a percentage of
/// the line. A conic stop's angle is stored as its percentage of a turn.
/// </summary>
public readonly record struct CssGradientStopPosition(LinearLengthPercentage Offset)
{
    public static CssGradientStopPosition Percent(double percent) => new(LinearLengthPercentage.Percentage(percent));

    public static CssGradientStopPosition Px(double px) => new(LinearLengthPercentage.Length(px));

    /// <summary>The position as a fraction of a line <paramref name="lineLengthPx"/> long; px count for nothing on a line of no length.</summary>
    public double ResolveFraction(double lineLengthPx)
        => lineLengthPx <= 0 ? Offset.Percent / 100.0 : Offset.Resolve(lineLengthPx) / lineLengthPx;
}
