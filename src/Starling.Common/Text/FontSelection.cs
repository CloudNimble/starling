// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Text;

/// <summary>The slope a computed <c>font-style</c> asks for.</summary>
public enum FontStyleKind
{
    Normal = 0,
    Italic,
    Oblique,
}

/// <summary>
/// A computed <c>font-style</c> (CSS Fonts 4 §2.4): <c>normal</c>,
/// <c>italic</c>, or <c>oblique</c> with an angle in degrees from -90 to 90.
/// The default value is <c>normal</c>.
/// </summary>
public readonly record struct FontStyleRequest
{
    /// <summary>The angle of a bare <c>oblique</c>.</summary>
    public const float DefaultObliqueAngle = 14f;

    private FontStyleRequest(FontStyleKind kind, float angle)
    {
        Kind = kind;
        ObliqueAngle = angle;
    }

    public static FontStyleRequest Normal => default;

    public static FontStyleRequest Italic => new(FontStyleKind.Italic, 0f);

    /// <summary>An oblique request; <paramref name="degrees"/> is clamped to
    /// the -90 to 90 range the property allows.</summary>
    public static FontStyleRequest Oblique(float degrees) => new(FontStyleKind.Oblique, Math.Clamp(degrees, -90f, 90f));

    public FontStyleKind Kind { get; }

    /// <summary>The oblique angle in degrees; zero unless <see cref="Kind"/>
    /// is <see cref="FontStyleKind.Oblique"/>.</summary>
    public float ObliqueAngle { get; }
}

/// <summary>
/// The style values a font request carries besides its family list:
/// <paramref name="Weight"/> (1 to 1000), <paramref name="Width"/> (the
/// <c>font-stretch</c> percentage) and <paramref name="Style"/>.
/// </summary>
public readonly record struct FontSelection(float Weight, float Width, FontStyleRequest Style)
{
    /// <summary>The initial values: weight 400, width 100%, normal style.</summary>
    public static FontSelection Default => new(400f, 100f, FontStyleRequest.Normal);
}
