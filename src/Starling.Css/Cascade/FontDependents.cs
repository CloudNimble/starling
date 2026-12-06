// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Properties;
using Starling.Css.Values;

namespace Starling.Css.Cascade;

/// <summary>
/// The specified values in an element's computed style that depend on its
/// font or its parent's. An animated or transitioning font re-resolves them
/// for a frame without running the cascade again.
/// </summary>
/// <param name="FontSize">The specified font size when it is relative to the parent's font, <c>1em</c> when inherited; null when absolute.</param>
/// <param name="LineHeight">The specified line height when it is a font-relative length; a number or <c>normal</c> follows the font without it.</param>
/// <param name="Lengths">Other properties specified with font-relative units.</param>
/// <param name="Inherited">Inherited properties taken from a parent whose value depends on the font.</param>
internal sealed record FontDependents(
    CssValue? FontSize,
    CssValue? LineHeight,
    IReadOnlyList<KeyValuePair<PropertyId, CssValue>> Lengths,
    IReadOnlyList<PropertyId> Inherited)
{
    /// <summary>The common case: an inherited font size and nothing else.</summary>
    public static FontDependents InheritedFontSize { get; } = new(new CssLength(1, CssLengthUnit.Em), null, [], []);

    /// <summary>True when an element inheriting <paramref name="property"/> from this one inherits a font-dependent value.</summary>
    public bool Covers(PropertyId property)
    {
        if (property == PropertyId.LineHeight && LineHeight is not null)
        {
            return true;
        }

        foreach (var length in Lengths)
        {
            if (length.Key == property)
            {
                return true;
            }
        }

        foreach (var inherited in Inherited)
        {
            if (inherited == property)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>These dependents without <paramref name="overridden"/>, whose values now come from elsewhere; null when none remain.</summary>
    public FontDependents? Without(IReadOnlyDictionary<PropertyId, CssValue> overridden)
    {
        var fontSize = overridden.ContainsKey(PropertyId.FontSize) ? null : FontSize;
        var lineHeight = overridden.ContainsKey(PropertyId.LineHeight) ? null : LineHeight;
        var lengths = Lengths.Where(l => !overridden.ContainsKey(l.Key)).ToArray();
        var inherited = Inherited.Where(p => !overridden.ContainsKey(p)).ToArray();
        if (fontSize is null && lineHeight is null && lengths.Length == 0 && inherited.Length == 0)
        {
            return null;
        }

        return lengths.Length == Lengths.Count && inherited.Length == Inherited.Count
            && ReferenceEquals(fontSize, FontSize) && ReferenceEquals(lineHeight, LineHeight)
            ? this
            : new FontDependents(fontSize, lineHeight, lengths, inherited);
    }
}

/// <summary>
/// Resolves an element's font-dependent values for one frame, when its own
/// font or its parent's is animated (CSS Values 4 §6.1.1: font-relative
/// lengths compute against the element's computed font).
/// </summary>
internal static class FontFrame
{
    /// <summary>
    /// <paramref name="style"/> under a parent whose frame style is
    /// <paramref name="parentFrame"/>: the font size, line height and
    /// font-relative lengths resolve again, and inherited font-dependent
    /// values come from the parent's frame.
    /// </summary>
    public static ComputedStyle FollowParent(ComputedStyle style, ComputedStyle parentFrame)
    {
        if (style.FontDependents is not { } dependents)
        {
            return style;
        }

        var parent = parentFrame.LengthContext;
        var parentFontPx = parent.FontSizePx;
        var fontSizeContext = style.FontSizeContext with
        {
            FontSizePx = parentFontPx,
            LineHeightPx = parent.LineHeightPx,
            XHeightPx = parentFontPx * 0.5,
            CapHeightPx = parentFontPx * 0.7,
            ZeroAdvancePx = parentFontPx * 0.5,
            IcAdvancePx = parentFontPx,
            PercentageBasisPx = parentFontPx,
        };

        var fontPx = dependents.FontSize is { } fontSize
            ? StyleEngine.ResolveFontSizeValue(fontSize, parentFontPx, fontSizeContext)
            : style.LengthContext.FontSizePx;
        var overrides = new Dictionary<PropertyId, CssValue>();
        var context = Resolve(style, fontPx, fontSizeContext, parentFrame, animatedLineHeight: null, overrides);
        return overrides.Count == 0 && context.Equals(style.LengthContext)
            ? style
            : style.WithFrameFont(overrides, context, fontSizeContext);
    }

    /// <summary>
    /// Adds to <paramref name="overrides"/> the element's font-dependent
    /// values for a font of <paramref name="fontPx"/>, and returns the length
    /// context they resolved against. <paramref name="parentFrame"/>, when
    /// given, supplies inherited values; <paramref name="animatedLineHeight"/>,
    /// when given, is the frame's computed line height.
    /// </summary>
    public static CssResolutionContext Resolve(
        ComputedStyle style,
        double fontPx,
        CssResolutionContext fontSizeContext,
        ComputedStyle? parentFrame,
        CssValue? animatedLineHeight,
        Dictionary<PropertyId, CssValue> overrides)
    {
        var dependents = style.FontDependents;
        var context = style.LengthContext;
        var scale = context.FontSizePx > 0 ? fontPx / context.FontSizePx : 1;
        var scaled = context with
        {
            FontSizePx = fontPx,
            XHeightPx = context.XHeightPx * scale,
            CapHeightPx = context.CapHeightPx * scale,
            ZeroAdvancePx = context.ZeroAdvancePx * scale,
            IcAdvancePx = context.IcAdvancePx * scale,
        };

        if (fontPx != context.FontSizePx)
        {
            overrides[PropertyId.FontSize] = new CssLength(fontPx, CssLengthUnit.Px);
        }

        // A normal line height scales with the font's metrics.
        var normalPx = style.Get(PropertyId.LineHeight) is CssKeyword ? context.LineHeightPx * scale : fontPx * 1.2;
        CssValue lineHeight;
        if (animatedLineHeight is not null)
        {
            lineHeight = animatedLineHeight;
        }
        else if (dependents?.LineHeight is { } specified)
        {
            lineHeight = CssCalcResolver.Resolve(specified, scaled with { LineHeightPx = fontSizeContext.LineHeightPx, PercentageBasisPx = fontPx });
            overrides[PropertyId.LineHeight] = lineHeight;
        }
        else if (parentFrame is not null && dependents?.Inherited.Contains(PropertyId.LineHeight) == true)
        {
            lineHeight = parentFrame.Get(PropertyId.LineHeight);
            overrides[PropertyId.LineHeight] = lineHeight;
        }
        else
        {
            lineHeight = style.Get(PropertyId.LineHeight);
        }

        scaled = scaled with { LineHeightPx = StyleEngine.LineHeightPx(lineHeight, fontPx, normalPx, scaled) };
        if (dependents is null)
        {
            return scaled;
        }

        foreach (var (property, specified) in dependents.Lengths)
        {
            overrides[property] = CssCalcResolver.Resolve(specified, scaled);
        }

        if (parentFrame is not null)
        {
            foreach (var property in dependents.Inherited)
            {
                overrides[property] = parentFrame.Get(property);
            }
        }

        return scaled;
    }
}
