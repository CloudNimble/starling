// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using Starling.Css.Values;

namespace Starling.Css.Transforms;

/// <summary>
/// The lengths a transform needs at used-value time: the reference box that
/// percentages resolve against and the font sizes for a font-relative length
/// that reached paint unresolved, as a keyframe value does.
/// </summary>
public readonly record struct TransformContext(double Width, double Height, double FontSizePx, double RootFontSizePx)
{
    /// <summary>A zero-sized reference box with the initial 16px font.</summary>
    public static TransformContext Empty { get; } = new(0, 0, 16, 16);

    /// <summary>The length in px, with font-relative units taken from this context.</summary>
    public double ToPx(CssLength length) => length.Unit switch
    {
        CssLengthUnit.Px => length.Value,
        CssLengthUnit.Em => length.Value * FontSizePx,
        CssLengthUnit.Rem => length.Value * RootFontSizePx,
        _ when length.Unit.IsAbsolute() => length.Unit.AbsoluteToPx(length.Value),
        _ => CssCalcResolver.ResolveToPx(length, CssResolutionContext.Default),
    };
}

/// <summary>
/// A <c>&lt;length-percentage&gt;</c> transform argument, kept unresolved until
/// used-value time.
/// </summary>
public abstract record LengthPercentage
{
    private protected LengthPercentage()
    {
    }

    public static LengthPercentage Zero { get; } = new Fixed(new CssLength(0, CssLengthUnit.Px));

    /// <summary>The px value, with percentages taken of <paramref name="basis"/>.</summary>
    public abstract double Resolve(double basis, in TransformContext context);

    /// <summary>True for a length with a unit other than px or an absolute unit, or any percentage.</summary>
    public abstract bool NeedsContext { get; }

    public abstract bool IsZero { get; }

    /// <summary>A length in any unit.</summary>
    public sealed record Fixed(CssLength Length) : LengthPercentage
    {
        public override double Resolve(double basis, in TransformContext context) => context.ToPx(Length);

        public override bool NeedsContext => !Length.Unit.IsAbsolute();

        public override bool IsZero => Length.Value == 0;

        public override string ToString() => Length.Unit == CssLengthUnit.Px
            ? TransformMatrix.FormatNumber(Length.Value) + "px"
            : Length.ToString();
    }

    /// <summary>A percentage of the reference box axis.</summary>
    public sealed record Percent(double Value) : LengthPercentage
    {
        public override double Resolve(double basis, in TransformContext context) => Value / 100 * basis;

        public override bool NeedsContext => true;

        public override bool IsZero => Value == 0;

        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>A <c>calc()</c> that mixes lengths and percentages.</summary>
    public sealed record Mixed(CssCalc Calc) : LengthPercentage
    {
        public override double Resolve(double basis, in TransformContext context)
        {
            var resolved = CssCalcResolver.Resolve(Calc, CssResolutionContext.Default with
            {
                FontSizePx = context.FontSizePx,
                RootFontSizePx = context.RootFontSizePx,
                PercentageBasisPx = basis,
            });
            return resolved switch
            {
                CssLength length => context.ToPx(length),
                CssNumber number => number.Value,
                _ => 0,
            };
        }

        public override bool NeedsContext => true;

        public override bool IsZero => false;

        public override string ToString() => Calc.ToString();
    }
}
