// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Parser;

namespace Starling.Css.Cssom;

/// <summary>The descriptors of a <c>@font-face</c> rule (CSS Fonts 4 §15.1
/// CSSFontFaceDescriptors). An edit reaches the rule's cascade form.</summary>
public sealed class CssomFontFaceDescriptors : CssStyleDeclaration
{
    private readonly CssomDeclarationBlock _block;
    private readonly CssomFontFaceRule _rule;

    internal CssomFontFaceDescriptors(IReadOnlyList<CssDeclaration> declarations, CssomFontFaceRule rule)
    {
        _rule = rule;
        _block = new CssomDeclarationBlock(declarations, DeclarationContext.FontFace) { Changed = rule.OnStyleChanged };
    }

    internal IReadOnlyList<CssDeclaration> Declarations => _block.Declarations;

    public override CssomRule? ParentRule => _rule;

    public override string CssText
    {
        get => _block.CssText;
        set => _block.CssText = value;
    }

    public override int Count => _block.Count;

    public override string ItemName(int index) => _block.ItemName(index);

    public override string GetPropertyValue(string property) => _block.GetPropertyValue(property);

    public override string GetPropertyPriority(string property) => _block.GetPropertyPriority(property);

    public override void SetProperty(string property, string value, string? priority) => _block.SetProperty(property, value, priority);

    public override string RemoveProperty(string property) => _block.RemoveProperty(property);

    public string AscentOverride
    {
        get => GetPropertyValue("ascent-override");
        set => SetProperty("ascent-override", value, string.Empty);
    }

    public string DescentOverride
    {
        get => GetPropertyValue("descent-override");
        set => SetProperty("descent-override", value, string.Empty);
    }

    public string FontDisplay
    {
        get => GetPropertyValue("font-display");
        set => SetProperty("font-display", value, string.Empty);
    }

    public string FontFamily
    {
        get => GetPropertyValue("font-family");
        set => SetProperty("font-family", value, string.Empty);
    }

    public string FontFeatureSettings
    {
        get => GetPropertyValue("font-feature-settings");
        set => SetProperty("font-feature-settings", value, string.Empty);
    }

    public string FontLanguageOverride
    {
        get => GetPropertyValue("font-language-override");
        set => SetProperty("font-language-override", value, string.Empty);
    }

    public string FontNamedInstance
    {
        get => GetPropertyValue("font-named-instance");
        set => SetProperty("font-named-instance", value, string.Empty);
    }

    public string FontSize
    {
        get => GetPropertyValue("font-size");
        set => SetProperty("font-size", value, string.Empty);
    }

    public string FontStretch
    {
        get => GetPropertyValue("font-stretch");
        set => SetProperty("font-stretch", value, string.Empty);
    }

    public string FontStyle
    {
        get => GetPropertyValue("font-style");
        set => SetProperty("font-style", value, string.Empty);
    }

    public string FontVariationSettings
    {
        get => GetPropertyValue("font-variation-settings");
        set => SetProperty("font-variation-settings", value, string.Empty);
    }

    public string FontWeight
    {
        get => GetPropertyValue("font-weight");
        set => SetProperty("font-weight", value, string.Empty);
    }

    public string FontWidth
    {
        get => GetPropertyValue("font-width");
        set => SetProperty("font-width", value, string.Empty);
    }

    public string LineGapOverride
    {
        get => GetPropertyValue("line-gap-override");
        set => SetProperty("line-gap-override", value, string.Empty);
    }

    public string SizeAdjust
    {
        get => GetPropertyValue("size-adjust");
        set => SetProperty("size-adjust", value, string.Empty);
    }

    public string Src
    {
        get => GetPropertyValue("src");
        set => SetProperty("src", value, string.Empty);
    }

    public string SubscriptPositionOverride
    {
        get => GetPropertyValue("subscript-position-override");
        set => SetProperty("subscript-position-override", value, string.Empty);
    }

    public string SubscriptSizeOverride
    {
        get => GetPropertyValue("subscript-size-override");
        set => SetProperty("subscript-size-override", value, string.Empty);
    }

    public string SuperscriptPositionOverride
    {
        get => GetPropertyValue("superscript-position-override");
        set => SetProperty("superscript-position-override", value, string.Empty);
    }

    public string SuperscriptSizeOverride
    {
        get => GetPropertyValue("superscript-size-override");
        set => SetProperty("superscript-size-override", value, string.Empty);
    }

    public string UnicodeRange
    {
        get => GetPropertyValue("unicode-range");
        set => SetProperty("unicode-range", value, string.Empty);
    }
}
