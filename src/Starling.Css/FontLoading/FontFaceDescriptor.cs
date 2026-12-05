// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.FontLoading;

/// <summary>A <c>FontFace</c> attribute and the <c>@font-face</c> descriptor
/// it reflects (CSS Font Loading 3 §2).</summary>
public enum FontFaceDescriptor
{
    Unknown = 0,
    Family,
    Style,
    Weight,
    Stretch,
    UnicodeRange,
    FeatureSettings,
    VariationSettings,
    Display,
    AscentOverride,
    DescentOverride,
    LineGapOverride,
}

internal static class FontFaceDescriptors
{
    public static readonly FontFaceDescriptor[] All =
    [
        FontFaceDescriptor.Family,
        FontFaceDescriptor.Style,
        FontFaceDescriptor.Weight,
        FontFaceDescriptor.Stretch,
        FontFaceDescriptor.UnicodeRange,
        FontFaceDescriptor.FeatureSettings,
        FontFaceDescriptor.VariationSettings,
        FontFaceDescriptor.Display,
        FontFaceDescriptor.AscentOverride,
        FontFaceDescriptor.DescentOverride,
        FontFaceDescriptor.LineGapOverride,
    ];

    /// <summary>The <c>@font-face</c> descriptor name. <c>stretch</c> also
    /// reads <c>font-width</c>, its CSS Fonts 4 name.</summary>
    public static string CssName(FontFaceDescriptor descriptor) => descriptor switch
    {
        FontFaceDescriptor.Family => "font-family",
        FontFaceDescriptor.Style => "font-style",
        FontFaceDescriptor.Weight => "font-weight",
        FontFaceDescriptor.Stretch => "font-stretch",
        FontFaceDescriptor.UnicodeRange => "unicode-range",
        FontFaceDescriptor.FeatureSettings => "font-feature-settings",
        FontFaceDescriptor.VariationSettings => "font-variation-settings",
        FontFaceDescriptor.Display => "font-display",
        FontFaceDescriptor.AscentOverride => "ascent-override",
        FontFaceDescriptor.DescentOverride => "descent-override",
        FontFaceDescriptor.LineGapOverride => "line-gap-override",
        _ => throw new ArgumentOutOfRangeException(nameof(descriptor)),
    };

    /// <summary>The <c>FontFaceDescriptors</c> dictionary default.</summary>
    public static string Default(FontFaceDescriptor descriptor) => descriptor switch
    {
        FontFaceDescriptor.Family => string.Empty,
        FontFaceDescriptor.UnicodeRange => "U+0-10FFFF",
        FontFaceDescriptor.Display => "auto",
        _ => "normal",
    };
}
