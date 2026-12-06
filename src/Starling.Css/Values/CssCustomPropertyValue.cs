// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Parser;

namespace Starling.Css.Values;

/// <summary>
/// A custom property value in a keyframe or transition: its tokens, which may
/// still hold <c>var()</c>. It interpolates discretely (CSS Properties and
/// Values API 1 §2.6). Two values are equal when they serialize the same.
/// </summary>
public sealed record CssCustomPropertyValue(IReadOnlyList<CssComponentValue> Tokens) : CssValue
{
    /// <summary>The value as <c>getPropertyValue</c> serializes it.</summary>
    public string Text => _text ??= ComputedStyle.SerializeCustomProperty(Tokens);

    private string? _text;

    public bool Equals(CssCustomPropertyValue? other)
        => other is not null && (ReferenceEquals(Tokens, other.Tokens) || string.Equals(Text, other.Text, StringComparison.Ordinal));

    public override int GetHashCode() => Text.GetHashCode(StringComparison.Ordinal);
}
