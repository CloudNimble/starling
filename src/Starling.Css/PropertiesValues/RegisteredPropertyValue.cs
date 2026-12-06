// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Values;

namespace Starling.Css.PropertiesValues;

/// <summary>
/// The computed value of a registered custom property in a keyframe or
/// transition: tokens that match <see cref="Syntax"/>, which interpolates them
/// (CSS Properties and Values API 1 §2.6). Two values are equal when their
/// syntax is the same and they serialize the same.
/// </summary>
internal sealed record RegisteredPropertyValue(IReadOnlyList<CssComponentValue> Tokens, CustomPropertySyntax Syntax) : CssValue
{
    public string Text => _text ??= ComputedStyle.SerializeCustomProperty(Tokens);

    private string? _text;

    public bool Equals(RegisteredPropertyValue? other)
        => other is not null && ReferenceEquals(Syntax, other.Syntax)
            && (ReferenceEquals(Tokens, other.Tokens) || string.Equals(Text, other.Text, StringComparison.Ordinal));

    public override int GetHashCode() => Text.GetHashCode(StringComparison.Ordinal);
}
