// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.TypedOm;

/// <summary>
/// CSS Typed OM 1 § 2 <c>CSSStyleValue</c>: the base of every Typed OM value.
/// </summary>
public abstract class CssStyleValue
{
    private protected CssStyleValue()
    {
    }

    /// <summary>The serialization of § 6 for a value built from its parts.</summary>
    internal abstract string Serialize();

    /// <summary>The stringification behavior.</summary>
    /// <exception cref="CssRangeError">A <c>CSSUnparsedValue</c> refers to itself.</exception>
    public string Stringify() => Serialize();

    public override string ToString() => Stringify();

    /// <summary>"Parse a CSSStyleValue" with parseMultiple false.</summary>
    /// <exception cref="CssTypeError">The property is unknown or the text does not match its grammar.</exception>
    public static CssStyleValue Parse(string property, string cssText) => CssStyleValueParser.Parse(property, cssText, multiple: false)[0];

    /// <summary>"Parse a CSSStyleValue" with parseMultiple true: one value per iteration.</summary>
    /// <exception cref="CssTypeError">The property is unknown or the text does not match its grammar.</exception>
    public static IReadOnlyList<CssStyleValue> ParseAll(string property, string cssText) => CssStyleValueParser.Parse(property, cssText, multiple: true);
}

/// <summary>A direct <c>CSSStyleValue</c> (§ 2.1): a value with no more specific
/// class. It is valid only for the property it was reified for.</summary>
internal sealed class CssPropertyStyleValue(string associatedProperty, string text) : CssStyleValue
{
    public string AssociatedProperty { get; } = associatedProperty;

    internal override string Serialize() => text;
}

/// <summary>CSS Typed OM 1 § 4.2 <c>CSSKeywordValue</c>.</summary>
public sealed class CssKeywordValue : CssStyleValue
{
    private string _value;

    /// <summary>Throws <see cref="CssTypeError"/> when <paramref name="value"/> is empty.</summary>
    public CssKeywordValue(string value)
    {
        _value = Checked(value);
    }

    /// <summary>Throws <see cref="CssTypeError"/> when set to the empty string.</summary>
    public string Value
    {
        get => _value;
        set => _value = Checked(value);
    }

    internal override string Serialize() => _value;

    private static string Checked(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Length == 0 ? throw new CssTypeError("A keyword cannot be empty.") : value;
    }
}

/// <summary>CSS Typed OM 1 § 4.6 <c>CSSImageValue</c>: an opaque &lt;image&gt;.</summary>
public sealed class CssImageValue : CssStyleValue
{
    private readonly string _text;

    internal CssImageValue(string text)
    {
        _text = text;
    }

    internal override string Serialize() => _text;
}
